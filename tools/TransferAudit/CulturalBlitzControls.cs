using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void BlitzControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        const string kind="use_affinity_ability",op="OrderUseCulturalAffinity";
        J Jx(object v)=>JsonSerializer.SerializeToElement(v);
        J View(bool post){
            int frame=post?1275:1272;
            return Jx(new{Meta=new{EmpireIndex=0,Turn=7,IsAlive=true,GameId="g",LoadId="l",SandboxFrame=frame,BridgeVersion="0.6.20",
                NumberOfMajorEmpires=4,SeatObservationSequence=post?316:315,WorldWidth=76,WorldHeight=40},
                Economy=new{FixedPointScale=1000,MoneyStockRaw=post?1000:11000,InfluenceStockRaw=post?16500:9000,
                    MoneyStockExact=post?1:11,InfluenceStockExact=post?16.5M:9},
                EraAndCulture=new{AffinityOrientation="Cultural",AffinityTargets=new{Ability=CulturalBlitz,Turn=7,ViewerEmpireIndex=0,
                    SandboxFrame=frame,Targets=new[]{new{TargetId=29,MoneyCost=10,CooldownTurns=post?2:0,
                        FailureFlags=post?"ActionNotReady, NotEnoughMoney":"None"}}}},
                UnavailableSections=Array.Empty<string>(),
                Map=new{HexTilesIncluded=true,ExploredTerritories=new[]{new{TerritoryIndex=29,SettlementGuid=966,
                    SettlementCenterTileIndex=2432,SettlementStatus="Camp",OwnerEmpireIndex=0,DominantCultureEmpireIndex=post?0:-1}}},
                Settlements=new[]{new{SettlementGuid=966,Column=0,Row=32,TileIndex=2432,Status="Camp"}}});
        }
        var receipt=Jx(new{ActionType=kind,ActionId="cast",OrderType=op,Succeeded=true,IsTimeout=false,OrderResponse="Valid",
            PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()});
        var w=new ActionWitness(7,0,1,11,1275,kind,op,Jx(new{ability=CulturalBlitz,territoryIndex="29"}),
            Jx(new{ability=CulturalBlitz,territoryId="29"}),View(false),View(true),"",null){Primary=receipt};
        bool Ok(ActionWitness z)=>CulturalTransition(z,out _,out _);
        check(CulturalTransition(w,out var a,out var b),"34.blitz-camp-action");
        check(a.Dominant==-1 && b.Dominant==0 && b.Influence-a.Influence==7.5M && b.Money==1 && b.Cooldown==2,"34.blitz-delta");
        foreach(var (key,mut) in new (string,Action<JsonNode>)[]{
            ("turn",x=>x["Meta"]!["Turn"]=8),("old",x=>x["Meta"]!["SeatObservationSequence"]=315),
            ("frame",x=>x["Meta"]!["SandboxFrame"]=1274),("viewer",x=>x["Meta"]!["EmpireIndex"]=1),
            ("load",x=>x["Meta"]!["LoadId"]="new"),("game",x=>x["Meta"]!["GameId"]="other"),
            ("unavailable",x=>x["UnavailableSections"]!.AsArray().Add("Map")),
            ("price",x=>x["Economy"]!["MoneyStockExact"]=2),("debit",x=>x["Economy"]!["MoneyStockRaw"]=2000),
            ("credit",x=>x["Economy"]!["InfluenceStockRaw"]=16501),("no-influence",x=>x["Economy"]!["InfluenceStockExact"]=null),
            ("camp",x=>x["Settlements"]![0]!["SettlementGuid"]=967),("place",x=>x["Settlements"]![0]!["Column"]=3),
            ("owner",x=>x["Map"]!["ExploredTerritories"]![0]!["OwnerEmpireIndex"]=1),
            ("dominant",x=>x["Map"]!["ExploredTerritories"]![0]!["DominantCultureEmpireIndex"]=2),
            ("region",x=>x["Map"]!["ExploredTerritories"]![0]!["TerritoryIndex"]=28),
            ("menu",x=>x["EraAndCulture"]!["AffinityTargets"]!["ViewerEmpireIndex"]=1),
            ("orientation",x=>x["EraAndCulture"]!["AffinityOrientation"]="Builder"),
            ("clock",x=>x["EraAndCulture"]!["AffinityTargets"]!["Targets"]![0]!["CooldownTurns"]=0),
            ("timer",x=>x["EraAndCulture"]!["AffinityTargets"]!["Targets"]![0]!["CooldownTurns"]=null),
            ("ready",x=>x["EraAndCulture"]!["AffinityTargets"]!["Targets"]![0]!["FailureFlags"]="None"),
            ("repeat",x=>{var list=x["EraAndCulture"]!["AffinityTargets"]!["Targets"]!.AsArray();list.Add(list[0]!.DeepClone());})})
            check(!Ok(w with{After=edit(w.After,mut)}),"34.blitz-"+key);
        check(!Ok(w with{Before=edit(w.Before,n=>n["EraAndCulture"]!["AffinityTargets"]!["Targets"]![0]!["MoneyCost"]=9)}),"34.blitz-wrong-price");
        check(!Ok(w with{Args=edit(w.Args,n=>n["territoryId"]="27")}),"34.blitz-selector");
        check(!Ok(w with{Parameters=edit(w.Parameters,n=>n["cityId"]="966")}),"34.blitz-extra");
        check(!Ok(w with{Primary=edit(receipt,n=>n["PostOrderResponseValue"]=2)}),"34.blitz-invalid");
        SimulationWitness Sample(bool after){
            int frame=after?1275:1272;
            var raw=new{Seat=0,Frame=frame+1,EconomicReadback=1,RegionReadback=1,OwnCultureReadback=1,
                Balances=new{Money=after?1000:11000,Influence=after?16500:9000},
                Settlements=new[]{new{Id=966,Column=0,Row=32,Status="Camp",Land=new{Territories=new[]{29},ReverseLinks=true,
                    Dominance=new{Viewer=0,Updated=frame,Areas=new[]{new{Territory=29,OwnerMatches=true,SelfDominant=after}}}}}}};
            return new(7,0,frame,76,40,1000,Jx(raw),"test",Jx(new{DetailSchema=3,EconomicReadback=1,OwnCultureReadback=1,
                Seats=new[]{new{Simulation=raw}}}));
        }
        var left=Sample(false);var right=Sample(true);
        check(DominanceSchema(left.Snapshot)==1 && DominanceSchema(Jx(new{}))==0 &&
            DominanceSchema(edit(left.Snapshot,n=>n["OwnCultureReadback"]=2))<0 &&
            DominanceSchema(edit(left.Snapshot,n=>n["Seats"]![0]!["Simulation"]!["OwnCultureReadback"]=2))<0 &&
            DominanceSchema(edit(left.Snapshot,n=>n.AsObject().Remove("OwnCultureReadback")))<0,"34.blitz-channel");
        string Direct(SimulationWitness last)=>BlitzTarget(w,left,last).State;
        check(Direct(right)=="Match","34.blitz-self-dominance");
        string Read(Action<JsonNode> m)=>Direct(right with{Actual=edit(right.Actual,m)});
        check(Read(n=>n.AsObject().Remove("OwnCultureReadback"))=="ContextOnly","34.blitz-older");
        check(Read(n=>n["Balances"]!["Money"]=1001)=="Mismatch","34.blitz-raw-charge");
        foreach(var (k,m,expected) in new (string,Action<JsonNode>,string)[]{
            ("reverse",n=>n["ReverseLinks"]=false,"Unavailable"),
            ("witness",n=>n["Dominance"]=null,"Unavailable"),
            ("viewer",n=>n["Dominance"]!["Viewer"]=1,"Unavailable"),
            ("future",n=>n["Dominance"]!["Updated"]=1277,"Unavailable"),
            ("region",n=>n["Dominance"]!["Areas"]![0]!["Territory"]=30,"Unavailable"),
            ("owner",n=>n["Dominance"]!["Areas"]![0]!["OwnerMatches"]=false,"Mismatch"),
            ("self",n=>n["Dominance"]!["Areas"]![0]!["SelfDominant"]=false,"Mismatch"),
            ("nullable",n=>n["Dominance"]!["Areas"]![0]!["SelfDominant"]=null,"Unavailable"),
            ("duplicate",n=>{var z=n["Dominance"]!["Areas"]!.AsArray();z.Add(z[0]!.DeepClone());},"Unavailable")})
            check(Read(n=>m(n["Settlements"]![0]!["Land"]!))==expected,"34.blitz-reader-"+k);
        const string historical="SUCCESS: aesthete_culture_bomb (territoryId=29) | Cultural Blitz | Influence 9 → 16.5 | Money 11 → 1 | QuotedMoneyCost=10 | CooldownRemaining=2t";
        string current=historical.Replace(" | Cooldown",BlitzCulture(a,b,"unreported")+" | Cooldown");
        bool? Status(string text)=>CulturalFeedback(w with{Body=text},a,b);
        check(Status(historical)==null && Status(current)==true,"34.blitz-history-vs-current");
        foreach(var pair in new[]{("16.5","16"),("11 → 1","11 → 0"),("29","30"),("unreported","another known empire"),
            ("1275","1276"),("2t","1t"),("10 |","1 |")})
            check(Status(current.Replace(pair.Item1,pair.Item2))==false,"34.blitz-text-"+pair.Item1);
        check(Status(current+"\nQuotedMoneyCost=0")==false && Status(current+"\n"+current)==false,"34.blitz-repeat-text");
    }
}
