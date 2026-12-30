using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void CreedControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Data(object x)=>JsonSerializer.SerializeToElement(x);
        J Frame(bool post){
            object creed=new{ReligionIndex=3,ReligionStatus="Active",Tier=0,LeaderEmpireIndex=2,
                AdoptedTenetNames=new[]{"poly"},FollowersCount=6,ViewerFollowers=1};
            var rule=new{TierIndex=1,CanChoose=false,FollowersThreshold=25,FailureFlags="NotEnoughFollowers"};
            var choice=new{DefinitionName="poly",IsAvailable=true,TierIndex=0,OwnerReligionIndex=(int?)null};
            return Data(new{Meta=new{EmpireIndex=2,Turn=9,GameId="g",LoadId="l",IsAlive=true,BridgeVersion="0.6.20",
                SandboxFrame=post?130:127,SeatObservationSequence=post?92:91},UnavailableSections=Array.Empty<string>(),
                Economy=new{TotalCitiesPopulation=9,TotalArmiesPopulation=2,TotalPopulationAndUnitsExact=11,FaithTotalExact=post?6:0},
                Religion=new{StateReligionIndex=post?3:-1,CurrentTierIndex=post?0:(int?)null,KnownReligions=post?new[]{creed}:[],
                    Tenets=new[]{choice},TenetTiers=new[]{rule},CanCreateFirstReligion=!post,FirstReligionPopulationThreshold=10,
                    NextTierFailureFlags="NotEnoughFollowers",StateReligionTotalFollowersCount=6,FollowersCount=1}});
        }
        string order="OrderCreateFirstReligion";
        J t=Data(new{ActionType="choose_religious_tenet",ActionId="a",OrderType=order,Succeeded=true,
            IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
            FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()});
        var w=new ActionWitness(9,2,1,8,130,"choose_religious_tenet",order,
            Data(new{tenetName="poly",orderKind=order,expectedTier="0",expectedReligion="-1"}),Data(new{tenet="poly"}),
            Frame(false),Frame(true),"",null){Primary=t};
        string basic="SUCCESS: Adopted Religious Tenet `poly` (StateReligionIndex=`3`, Tier=`0`)!";
        string extended=basic+" Founding check F127. Cities 9 + units 2 = 11, population threshold 10. Observed empire Faith 0 -> 6/t."+
            " Next tier check. F130 religionId=3, Tier 1. Religion-wide followers=6, threshold=25, followers in your empire=1,"+
            " CanChoose=False. NotEnoughFollowers. Short by 19 religion-wide. The catalogue may still list tenets.";
        var r=StateCreed(w);
        check(r is {Id:3,Tenet:"poly",Global:6,Local:1} && FaithDelivery(basic,r,130) &&
            FaithDelivery(extended,r,130),"55.faith");
        if(r==null)throw new InvalidDataException("Missing faith control");
        foreach(var term in new[]{"`poly`","Tier=`0`","population threshold 10","CanChoose=False","Short by 19",
            "followers=6","empire=1","threshold=25","F127","F130","0 -> 6"})
            check(!FaithDelivery(extended.Replace(term,"?"),r,130),"55.message-"+term);
        static JsonNode Info(JsonNode n)=>n["Religion"]!;
        static JsonNode Rel(JsonNode n)=>Info(n)["KnownReligions"]![0]!;
        foreach(var (name,change) in new (string,Action<JsonNode>)[]{
            ("load",n=>n["Meta"]!["LoadId"]="different"),("seat",n=>n["Meta"]!["EmpireIndex"]=0),
            ("frame",n=>n["Meta"]!["SandboxFrame"]=127),("age",n=>n["Meta"]!["SeatObservationSequence"]=91),
            ("leaders",n=>Rel(n)["LeaderEmpireIndex"]=3),("choice",n=>Rel(n)["AdoptedTenetNames"]![0]="other"),
            ("tier",n=>Rel(n)["Tier"]=1),("status",n=>Rel(n)["ReligionStatus"]="Closed"),
            ("followers",n=>Info(n)["FollowersCount"]=2),("false",n=>Info(n)["TenetTiers"]![0]!["CanChoose"]=true),
            ("id",n=>Info(n)["StateReligionIndex"]=4),("count",n=>Info(n)["KnownReligions"]!.AsArray().Add(Rel(n).DeepClone())),
            ("others",n=>Info(n)["StateReligionTotalFollowersCount"]=2)})
            check(StateCreed(w with{After=edit(w.After,change)})==null,"55.after-"+name);
        foreach(var (name,change) in new (string,Action<JsonNode>)[]{
            ("none",n=>Info(n).AsObject().Remove("StateReligionIndex")),
            ("some",n=>Info(n)["StateReligionIndex"]=2),("slot",n=>Info(n)["Tenets"]![0]!["TierIndex"]=2),
            ("available",n=>Info(n)["Tenets"]![0]!["IsAvailable"]=false),("leader",n=>Info(n)["Tenets"]![0]!["OwnerReligionIndex"]=2),
            ("total",n=>n["Economy"]!["TotalPopulationAndUnitsExact"]=8),("units",n=>n["Economy"]!["TotalArmiesPopulation"]=1)})
            check(StateCreed(w with{Before=edit(w.Before,change)})==null,"55.before-"+name);
        check(StateCreed(w with{Args=edit(w.Args,n=>n["tenet"]="neighbor")})==null &&
            StateCreed(w with{Parameters=edit(w.Parameters,n=>n.AsObject().Remove("orderKind"))})==null &&
            StateCreed(w with{Primary=edit(t,n=>n["Succeeded"]=false)})==null,"55.request");
        SimulationWitness Physical(bool post){
            int f=post?130:127,idx=post?3:-1;
            return new(9,2,f,76,43,1000,Data(new{Frame=f+1,Seat=2,FaithReadback=1,FaithMeasureReadback=1,
                OwnCreed=new{Owner=2,Index=idx,Tier=post?0:(int?)null,Selected=post?new[]{"poly"}:[]},
                FaithMeasures=new{Owner=2,Index=idx,People=11000,Faith=post?6000:0,Worldwide=post?6000:(int?)null,Leads=post}}),"test");
        }
        var a=Physical(false);var b=Physical(true);
        check(FaithTarget(w,a,b).State=="Match" && FaithTarget(w,a,b with{Frame=132}).State=="Unavailable" &&
            FaithTarget(w,a,b with{Actual=edit(b.Actual,n=>n.AsObject().Remove("FaithReadback"))}).State=="Unavailable","55.binding");
        foreach(var (name,change) in new (string,Action<JsonNode>)[]{
            ("tier",n=>n["OwnCreed"]!["Tier"]=2),("name",n=>n["OwnCreed"]!["Selected"]![0]="other"),
            ("rate",n=>n["FaithMeasures"]!["Faith"]=0),("world",n=>n["FaithMeasures"]!["Worldwide"]=1000),
            ("seat",n=>n["FaithMeasures"]!["Leads"]=false)})
            check(FaithTarget(w,a,b with{Actual=edit(b.Actual,change)}).State=="Mismatch","55.native-"+name);
    }
}
