using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void MigrationControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        const string kind="use_affinity_ability",op="OrderStealPopulationWithFarmerAffinity";
        J Data(object x)=>JsonSerializer.SerializeToElement(x);
        J Frame(bool post){
            int f=post?84:81;
            return Data(new{Meta=new{SeatObservationSequence=f+1,EmpireIndex=2,Turn=9,IsAlive=true,SandboxFrame=f,GameId="g",
                LoadId="l",WorldWidth=76,WorldHeight=43,NumberOfMajorEmpires=4,BridgeVersion="0.6.20"},UnavailableSections=Array.Empty<string>(),
                Economy=new{FixedPointScale=1000,InfluenceStockRaw=post?2750:19000,InfluenceStock=post?2.75M:19,InfluenceStockExact=post?2.75M:19},
                Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{new{TileIndex=2023,Column=47,Row=26,TerritoryIndex=41,VisibilityState="LiveVisible"}}},
                Settlements=new[]{new{SettlementGuid=736,TileIndex=2023,MainTerritoryIndex=41,Column=47,Row=26,Status="City",Population=post?9:6,
                    GrowthNet=post?-7.1M:12.4M,LiveMeasures=new{ExactYields=new{Population=post?9:6},Growth=new{Net=post?-7.1M:12.4M}}}},
                EraAndCulture=new{AffinityOrientation="Farmer",AffinityTargets=new{Ability=MigrationId,Turn=9,ViewerEmpireIndex=2,SandboxFrame=f,
                    Targets=new[]{new{TargetId=736,FailureFlags=post?"ActionNotReady":"None",PopulationGain=3,
                        CityOrderValid=!post,InfluenceCost=post?20:16.25M,CooldownTurns=post?2:(int?)null}}}}});
        }
        J t=Data(new{ActionType=kind,ActionId="a",OrderType=op,Succeeded=true,IsTimeout=false,OrderResponse="Valid",
            PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()});
        var w=new ActionWitness(9,2,1,20,84,kind,op,Data(new{settlementGuid="736",ability=MigrationId}),
            Data(new{cityId="736",ability=MigrationId}),Frame(false),Frame(true),"",null){Primary=t};
        InfluenceMirrorControls(check,edit,w);
        bool Bound(ActionWitness v)=>MigrationPair(v,out _,out _);
        check(MigrationPair(w,out var a,out var b) && a.Clock==null && b.Clock==2 && a.Price==16.25M &&
            b.Price==20 && b.Pop-a.Pop==3 && a.Food==12.4M && b.Food==-7.1M,"46.migration");
        foreach(var (k,mut) in new (string,Action<JsonNode>)[]{
            ("seat",n=>n["Meta"]!["EmpireIndex"]=1),("load",n=>n["Meta"]!["LoadId"]="wrong"),
            ("frame",n=>n["Meta"]!["SandboxFrame"]=81),("sequence",n=>n["Meta"]!["SeatObservationSequence"]=82),
            ("fog",n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged"),
            ("roster",n=>n["Settlements"]![0]!["SettlementGuid"]=735),("pop",n=>n["Settlements"]![0]!["Population"]=10),
            ("food",n=>n["Settlements"]![0]!["GrowthNet"]=7.1M),("funds",n=>n["Economy"]!["InfluenceStockRaw"]=2751),
            ("ability",n=>n["EraAndCulture"]!["AffinityTargets"]!["Ability"]="unknown"),
            ("flag",n=>n["EraAndCulture"]!["AffinityTargets"]!["Targets"]![0]!["FailureFlags"]="None"),
            ("ready",n=>n["EraAndCulture"]!["AffinityTargets"]!["Targets"]![0]!["CityOrderValid"]=true),
            ("clock",n=>n["EraAndCulture"]!["AffinityTargets"]!["Targets"]![0]!["CooldownTurns"]=0)})
            check(!Bound(w with{After=edit(w.After,mut)}),"46.migration-"+k);
        foreach(var k in new[]{"PopulationGain","InfluenceCost","CooldownTurns"})
            check(!Bound(w with{Before=edit(w.Before,n=>n["EraAndCulture"]!["AffinityTargets"]!["Targets"]![0]![k]=4)}),"46.wrong-"+k);
        check(!Bound(w with{Args=edit(w.Args,n=>n["cityId"]=731)}) && !Bound(w with{Parameters=edit(w.Parameters,n=>n["extra"]=1)}) &&
            !Bound(w with{Primary=edit(t,n=>n["PostOrderResponseValue"]=2)}),"46.migration-binding");
        const string prefix="SUCCESS: agrarian_steal_pop (cityId=736) | Population 6 → 9 | Influence 19 → 2.75 | Net food ";
        const string tail=" | CooldownRemaining=2t";
        const string text=prefix+"12.4 → -7.1/t | Preview +3 Population, cost 16.25 Influence | F81 -> F84 observed net changes."+tail;
        check(MigrationBody(prefix+"-7.1/t"+tail,a,b)==null && MigrationBody(text,a,b)==true,"46.both-receipts");
        foreach(var key in new[]{"736","6 → 9","19 → 2.75","12.4","-7.1","+3 Population","16.25","F81","F84","2t"})
            check(MigrationBody(text.Replace(key,"x"),a,b)==false,"46.delivery-"+key);
        SimulationWitness Sample(bool post){
            int f=post?84:81;
            return new(9,2,f,76,43,1000,Data(new{Seat=2,Frame=f+1,EconomicReadback=1,Balances=new{Influence=post?2750:19000},
                Settlements=new[]{new{Id=736,Status="City",Column=47,Row=26,Output=new{Population=post?9000:6000,Growth=post?-7100:12400}}}}),"test");
        }
        var l=Sample(false);var r=Sample(true);
        check(MigrationTarget(w,l,r).State=="Match" && MigrationTarget(w,l,r with{Frame=70}).State=="Unavailable","46.direct-scope");
        foreach(string k in new[]{"Growth","Population"})
            check(MigrationTarget(w,l,r with{Actual=edit(r.Actual,n=>n["Settlements"]![0]!["Output"]![k]=0)}).State=="Mismatch","46.direct-"+k);
        check(MigrationTarget(w,l,r with{Actual=edit(r.Actual,n=>n["Balances"]!["Influence"]=2000)}).State=="Mismatch","46.direct-funds");
    }
}
