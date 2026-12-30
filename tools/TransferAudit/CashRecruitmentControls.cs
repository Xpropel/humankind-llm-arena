using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void CashRecruitmentControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        int seq=0;void Test(bool ok)=>check(ok,"125.purchase.troop."+(++seq));
        J Data(object o)=>JsonSerializer.SerializeToElement(o);
        const string cmd="buyout_available_construction",order="OrderBuyoutAvailableConstruction",name="LandUnit_Trial";
        J Frame(bool pre){
            int n=pre?8:6;
            var meta=new{WorldWidth=6,WorldHeight=6,GameId="G",LoadId="L",IsAlive=true,EmpireIndex=0,Turn=9,
                SandboxFrame=pre?18:21,SeatObservationSequence=pre?12:13,
                CapturedAtUtc=pre?"2026-12-01T12:00:02Z":"2026-12-01T12:00:06Z"};
            var conditions=new{OwnRosterVerified=true,HasGoToAction=false,IsLockedByBattle=false};
            object Army(int id,int unit,int y)=>new{ArmyGuid=id,OwnerEmpireIndex=0,TileIndex=6*y+2,Column=2,Row=y,OwnCondition=conditions,
                GoToDestinationTileIndex=(int?)null,UnitsTotalCount=1,
                Units=new[]{new{UnitGuid=unit,DefinitionName=name,MovementRatioExact=0m,MovementRatio=0,HealthRatio=1}}};
            var army=Army(83,82,1);var added=Army(91,90,3);
            var coin=new{FixedPointScale=1000,MoneyStockRaw=pre?14500:4500,MoneyStockExact=pre?14.5m:4.5m,
                InfluenceStockRaw=9000,InfluenceStockExact=9};
            var jobs=new[]{"Food","Money","Science","Industry"}.Select((key,i)=>new{WorkplaceType=key,AssignedPopulation=i==0?n:0,MaxSlots=9});
            var item=new{DefinitionName=name,IsPositionable=false,Category="Unit",IsAvailable=true,OrderMoneyBuyoutExact=10m,PopulationInstantExact=2m};
            var city=new{SettlementGuid=42,Status="City",TileIndex=20,Column=2,Row=3,Name="Village",Population=n,
                QueuedPopulation=0,ObservedConstructionQueueLength=0,ConstructionQueue=Array.Empty<object>(),
                LiveMeasures=new{ExactYields=new{Population=n},QueuedPopulation=0,InvestedPopulation=0},
                Workplaces=jobs,UiInputs=new{AssignedPopulation=n},AvailableConstructions=new[]{item}};
            var hex=new{Column=2,Row=3,TileIndex=20,VisibilityState="LiveVisible",VisibleArmyGuid=pre?0:91};
            return Data(new{Meta=meta,Military=new{OwnArmies=pre?new[]{army}:new[]{army,added}},Economy=coin,
                Settlements=new[]{city},Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{hex}},UnavailableSections=Array.Empty<string>()});
        }
        SimulationWitness Direct(bool pre){
            int count=pre?8000:6000;var ids=pre?new[]{83}:new[]{83,91};
            var account=new{Population=count,Viewer=0,City=42,Queued=0,Invested=0};
            var city=new{Id=42,Column=2,Row=3,Status="City",PopulationLedger=account,Output=new{Population=count},
                Construction=new{Count=0,Items=Array.Empty<object>()}};
            int f=pre?18:21;
            var sim=new{Seat=0,Frame=f+1,EconomicReadback=1,PopulationReadback=1,TravelReadback=1,
                Balances=new{Money=pre?14500:4500,Influence=9000},Settlements=new[]{city},
                Armies=ids.Select(i=>new{Id=i,Column=2,Row=i==83?1:3,Units=new[]{i-1}}),
                Travel=ids.Select(i=>new{Id=i,Column=2,Row=i==83?1:3,Viewer=0,Active=false,Destination=(int?)null,
                    Units=new[]{new{Id=i-1,Movement=0,Health=1000}}})};
            var raw=new{Seat=0,Simulation=sim,OwnArmies=ids.Select(i=>new{Id=i,TileIndex=i==83?8:20,
                Members=new[]{new{Id=i-1,Name=name,MovementRaw=0,HealthRaw=1000}}})};
            var snapshot=Data(new{Game="G",Load="L",Turn=9,Frame=f,One=1000,Seats=new[]{raw},
                Utc=pre?"2026-12-01T12:00:01Z":"2026-12-01T12:00:05Z"});
            J actual=snapshot.P("Seats")[0].P("Simulation");
            return new(9,0,f,6,6,1000,actual,Digest(actual.GetRawText()),snapshot);
        }
        var tag=new{GameId="G",LoadId="L",Turn=9,ViewerEmpireIndex=0,ActionId="a",OrderType=order,SettlementGuid=42,
            ConstructionId=31,DefinitionName=name,HasBeenBuyWith="Money",OrderCurrencyType="Money",Completed=true,HasBeenBoughtOut=true,
            MoneyPaidExact=10m,InfluencePaidExact=0m,CompletionPopulationInvestedExact=2m,FailureFlags="None"};
        var t=Data(new{Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
            EngineFailureFlags=Array.Empty<string>(),OrderType=order,ActionId="a",ActionType=cmd,
            IsTimeout=false,FailureCode="",OutcomeKind=1,ObservedBuyout=tag});
        string text="SUCCESS: Native completion confirmed for LandUnit_Trial in settlement 42 using Money. Native payment 10 Money, 0 Influence. "+
            "Completion payment 2 Population. Later cityId=42 F21 | Jobs assigned/slots Food 6/9, Money 0/9, Science 0/9, Industry 0/9 | Queue empty.\n"+
            "Own cityId=42 F18 -> F21 | Treasury 14.5 -> 4.5 Money. Other changes may be included.\n"+
            "- **Updated this turn** Money=4.5\n  - *Affected City Shifts vs previous observation `[L2.4]`*: Village: Pop `8->6`";
        const string line="New own formation armyId=91 at (2,3) | unitId=90 LandUnit_Trial | Movement ratio 0 | Observed population 8 -> 6.";
        var w=new ActionWitness(9,0,1,3,21,cmd,order,Data(new{settlementGuid="42",currency="Money",constructibleName=name}),
            Data(new{cityId="42",item=name,mode="money",available=true}),Frame(true),Frame(false),text,null){Primary=t};
        var a=Direct(true);var b=Direct(false);var r=ReadCashRecruit(w);
        Test(r!=null);if(r==null)return;
        Test(CashEvidence(w,t)==null);Test(NativeRecruitment(w,r,a,b));Test(RecruitFeedback(w,r));Test(RecruitLine(w,r)==null);
        ActionWitness Full(string asset)=>w with{Body=text.Replace("- **Updated",asset+"\n- **Updated")};
        Test(RecruitLine(Full(line),r)==true && RecruitFeedback(Full(line),r));
        // A second unit can join a formation already at the purchase city.
        void Member(bool pre,JsonNode v){
            var roster=v["Military"]!["OwnArmies"]!.AsArray();
            if(pre)roster.Add(JsonNode.Parse(w.After.P("Military").P("OwnArmies")[1].GetRawText()));
            var group=roster[1]!;group["UnitsTotalCount"]=pre?1:2;
            var first=group["Units"]![0]!.DeepClone();first["UnitGuid"]=89;first["DefinitionName"]="LandUnit_Scout";
            if(pre)group["Units"]![0]=first;else group["Units"]!.AsArray().Add(first);
            v["Map"]!["ExploredHexTiles"]![0]!["VisibleArmyGuid"]=91;
        }
        var join=w with{Before=edit(w.Before,x=>Member(true,x)),After=edit(w.After,x=>Member(false,x))};
        var extra=ReadCashRecruit(join);Test(extra is {Joined:true,Army:"91",Unit:"90"});
        if(extra==null)return;
        string attached=line.Replace("New own","Added to existing own");
        string With(string value)=>text.Replace("- **Updated",value+"\n- **Updated");
        Test(RecruitLine(join,extra)==null && RecruitFeedback(join,extra));
        Test(RecruitLine(join with{Body=With(attached)},extra)==true && RecruitFeedback(join with{Body=With(attached)},extra));
        Test(!RecruitFeedback(join with{Body=With(line)},extra));
        Test(!RecruitFeedback(Full(attached),r));
        foreach(string key in new[]{"existing","91","90","LandUnit_Trial","ratio 0","8 -> 6"})
            Test(!RecruitFeedback(join with{Body=With(attached.Replace(key,"bad"))},extra));
        JsonNode Army(JsonNode v)=>v["Military"]!["OwnArmies"]![1]!;
        foreach(Action<JsonNode> mutate in new Action<JsonNode>[]{
            n=>Army(n)["TileIndex"]=3,n=>Army(n)["ArmyGuid"]=92,n=>Army(n)["Row"]=2,
            n=>Army(n)["OwnCondition"]!["HasGoToAction"]=true,n=>Army(n)["OwnCondition"]!["IsLockedByBattle"]=true,
            n=>Army(n)["Units"]![0]!["UnitGuid"]=90,n=>Army(n)["Units"]![0]!["DefinitionName"]="Other",
            n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibleArmyGuid"]=0})
            Test(ReadCashRecruit(join with{Before=edit(join.Before,mutate)})==null);
        foreach(Action<JsonNode> mutate in new Action<JsonNode>[]{
            n=>Army(n)["Units"]![1]!["UnitGuid"]=88,n=>Army(n)["Units"]![0]!["UnitGuid"]=83,
            n=>Army(n)["Units"]![1]!["DefinitionName"]="Other",n=>Army(n)["Units"]![0]!["DefinitionName"]="Other",
            n=>Army(n)["UnitsTotalCount"]=1,n=>Army(n)["OwnCondition"]!["OwnRosterVerified"]=false})
            Test(ReadCashRecruit(join with{After=edit(join.After,mutate)})==null);
        SimulationWitness Joined(SimulationWitness original,bool pre){
            J snapshot=edit(original.Snapshot,n=>{
                var side=n["Seats"]![0]!;var sim=side["Simulation"]!;
                if(pre){
                    var copy=JsonNode.Parse(b.Snapshot.GetRawText())!["Seats"]![0]!;
                    side["OwnArmies"]!.AsArray().Add(copy["OwnArmies"]![1]!.DeepClone());
                    foreach(var key in new[]{"Armies","Travel"})sim[key]!.AsArray().Add(copy["Simulation"]![key]![1]!.DeepClone());
                }
                var people=side["OwnArmies"]![1]!["Members"]!.AsArray();
                var slots=sim["Armies"]![1]!["Units"]!.AsArray();
                var trip=sim["Travel"]![1]!["Units"]!.AsArray();
                if(pre){people.Clear();slots.Clear();trip.Clear();}
                people.Add(new JsonObject{["Id"]=89,["Name"]="LandUnit_Scout",["MovementRaw"]=0,["HealthRaw"]=1000});
                slots.Add(89);
                trip.Add(new JsonObject{["Id"]=89,["Movement"]=0,["Health"]=1000});
            });
            J actual=snapshot.P("Seats")[0].P("Simulation");
            return original with{Actual=actual,NativeSha256=Digest(actual.GetRawText()),Snapshot=snapshot};
        }
        var old=Joined(a,true);var now=Joined(b,false);
        Test(NativeRecruitment(join,extra,old,now));
        Test(!NativeRecruitment(join,extra,a,now) && !NativeRecruitment(join,extra,old,b));
        foreach(Action<JsonNode> mutate in new Action<JsonNode>[]{
            n=>n["Seats"]![0]!["OwnArmies"]![1]!["Members"]![0]!["Name"]="Wrong",
            n=>n["Seats"]![0]!["OwnArmies"]![1]!["Members"]![0]!["Id"]=66,
            n=>n["Seats"]![0]!["Simulation"]!["Travel"]![1]!["Units"]![0]!["Id"]=90,
            n=>n["Seats"]![0]!["Simulation"]!["Armies"]![1]!["Units"]![0]=99}){
            J broken=edit(old.Snapshot,mutate);
            Test(!NativeRecruitment(join,extra,old with{Snapshot=broken,Actual=broken.P("Seats")[0].P("Simulation")},now));
        }
        JsonNode City(JsonNode x)=>x["Settlements"]![0]!;
        JsonNode Tail(JsonNode x)=>x["Military"]!["OwnArmies"]![1]!;
        JsonNode Unit(JsonNode x)=>Tail(x)["Units"]![0]!;
        JsonNode Ticket(JsonNode x)=>x["ObservedBuyout"]!;
        JsonNode Hex(JsonNode x)=>x["Map"]!["ExploredHexTiles"]![0]!;
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>Ticket(x)["ConstructionId"]=0,x=>Ticket(x)["InfluencePaidExact"]=2,x=>Ticket(x)["CompletionPopulationInvestedExact"]=1.2m,
            x=>Ticket(x)["CompletionMoneyPaidExact"]=10m,x=>Ticket(x)["HasBeenBuyWith"]="Population",
            x=>Ticket(x)["MoneyPaidExact"]=9,x=>Ticket(x)["PopulationInvested"]=2,x=>Ticket(x)["OrderCurrencyType"]=null,
            x=>Ticket(x)["SettlementGuid"]=99,x=>Ticket(x)["LoadId"]="x",x=>Ticket(x)["FailureFlags"]="Nonzero",
            x=>Ticket(x)["TileIndex"]=20,x=>Ticket(x)["Completed"]=false,x=>x["IsTimeout"]=true,
            x=>x["PostOrderResponseValue"]=0,x=>x["OutcomeKind"]=2,x=>x["OrderType"]="another"})
            Test(ReadCashRecruit(w with{Primary=edit(t,change)})==null);
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["Meta"]!["WorldSeed"]=7,x=>x["Meta"]!["SeatObservationSequence"]=0,x=>x["Meta"]!["SandboxFrame"]=-1,
            x=>x["Meta"]!["Turn"]=7,x=>x["Meta"]!["EmpireIndex"]=1,x=>x["UnavailableSections"]!.AsArray().Add("Map"),
            x=>City(x)["Population"]=2,x=>City(x)["QueuedPopulation"]=1,x=>City(x)["LiveMeasures"]!["InvestedPopulation"]=1,
            x=>City(x)["TileIndex"]=0,x=>City(x)["ObservedConstructionQueueLength"]=2,x=>x["Economy"]!["MoneyStockRaw"]=23,
            x=>x["Economy"]!["InfluenceStockExact"]=11,x=>Hex(x)["TileIndex"]=15,x=>Hex(x)["VisibilityState"]="ExploredFogged",
            x=>Hex(x)["VisibleArmyGuid"]=12,x=>x["Map"]!["ExploredHexTiles"]!.AsArray().Add(Hex(x).DeepClone()),
            x=>x["Military"]!["OwnArmies"]![0]!["OwnerEmpireIndex"]=2,
            x=>x["Military"]!["OwnArmies"]![0]!["Units"]![0]!["UnitGuid"]=90,
            x=>x["Military"]!["OwnArmies"]![0]!["Units"]![0]!["DefinitionName"]="other"}){
            Test(ReadCashRecruit(w with{Before=edit(w.Before,change)})==null);
            Test(ReadCashRecruit(w with{After=edit(w.After,change)})==null);
        }
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>Tail(x)["OwnCondition"]!["HasGoToAction"]=true,x=>Tail(x)["ArmyGuid"]=83,x=>Tail(x)["Row"]=2,
            x=>Unit(x)["MovementRatioExact"]=0.2m,x=>Unit(x)["DefinitionName"]="Other",x=>Unit(x)["UnitGuid"]=0,
            x=>Tail(x)["UnitsTotalCount"]=2,x=>Tail(x)["OwnCondition"]!["OwnRosterVerified"]=false,
            x=>Tail(x)["OwnCondition"]!["IsLockedByBattle"]=true,x=>x["Military"]!["OwnArmies"]!.AsArray().Add(Tail(x).DeepClone())})
            Test(ReadCashRecruit(w with{After=edit(w.After,change)})==null);
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>City(x)["AvailableConstructions"]![0]!["IsPositionable"]=true,x=>City(x)["AvailableConstructions"]![0]!["Category"]="District",
            x=>City(x)["AvailableConstructions"]![0]!["IsAvailable"]=false,
            x=>City(x)["AvailableConstructions"]!.AsArray().Add(City(x)["AvailableConstructions"]![0]!.DeepClone())})
            Test(ReadCashRecruit(w with{Before=edit(w.Before,change)})==null);
        JsonNode Player(JsonNode x)=>x["Seats"]![0]!;
        JsonNode Sim(JsonNode x)=>Player(x)["Simulation"]!;
        SimulationWitness Changed(SimulationWitness source,Action<JsonNode> change){
            var copy=edit(source.Snapshot,change);return source with{Snapshot=copy,Actual=copy.P("Seats")[0].P("Simulation")};
        }
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["Game"]="other",x=>x["Utc"]="2026-12-01T14:00:09Z",x=>Player(x)["Seat"]=2,x=>Sim(x)["Frame"]=1,
            x=>Sim(x)["Balances"]!["Money"]=123,x=>Sim(x)["Balances"]!["Influence"]=500,
            x=>City(Sim(x))["PopulationLedger"]!["Population"]=3000,x=>City(Sim(x))["Output"]!["Population"]=0,
            x=>City(Sim(x))["Construction"]!["Count"]=2,x=>Sim(x)["PopulationReadback"]=0,x=>Sim(x)["TravelReadback"]=0,
            x=>Sim(x)["Armies"]![0]!["Units"]![0]=9,x=>Player(x)["OwnArmies"]![0]!["Id"]=90}){
            Test(!NativeRecruitment(w,r,Changed(a,change),b));Test(!NativeRecruitment(w,r,a,Changed(b,change)));
        }
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>Sim(x)["Armies"]![1]!["Units"]![0]=89,x=>Sim(x)["Travel"]![1]!["Viewer"]=2,
            x=>Sim(x)["Travel"]![1]!["Units"]![0]!["Movement"]=1000,x=>Sim(x)["Travel"]![1]!["Units"]![0]!["Health"]=0,
            x=>Player(x)["OwnArmies"]![1]!["Members"]![0]!["Name"]="Other",x=>Player(x)["OwnArmies"]![1]!["TileIndex"]=19,
            x=>Sim(x)["Armies"]![1]!["Row"]=4})Test(!NativeRecruitment(w,r,a,Changed(b,change)));
        foreach(string piece in new[]{"10 Money","0 Influence","2 Population","LandUnit_Trial","cityId=42","F18","F21",
            "Treasury","Food 6/9","Queue empty","Money=4.5","8->6","Village"})
            Test(!RecruitFeedback(w with{Body=text.Replace(piece,"other")},r));
        foreach(string key in new[]{"armyId=91","(2,3)","unitId=90","LandUnit_Trial","ratio 0","8 -> 6"})
            Test(!RecruitFeedback(Full(line.Replace(key,"other")),r));
        Test(!RecruitFeedback(Full(line+"\n"+line),r));
        Test(!RecruitFeedback(w with{Body=text+"\n"+line},r));
        Test(ReadCashRecruit(w with{Before=edit(w.Before,x=>City(x)["AvailableConstructions"]![0]!["OrderMoneyBuyoutExact"]=8)})?.Price.Paid==10);
        // A direct recruitment coexists with a queued unit of the same definition.
        void Reserve(JsonNode x,int amount){
            var city=City(x);
            city["QueuedPopulation"]=amount;city["LiveMeasures"]!["QueuedPopulation"]=amount;
            city["ObservedConstructionQueueLength"]=1;
            city["ConstructionQueue"]=JsonSerializer.SerializeToNode(new[]{
                new{Category="Unit",QueueIndex=0,ConstructionId=32,DefinitionName=name,TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1}});
        }
        void Hold(JsonNode x){
            var town=City(Sim(x));town["PopulationLedger"]!["Queued"]=3000;
            town["Construction"]!["Count"]=1;
            town["Construction"]!["Items"]=JsonSerializer.SerializeToNode(new[]{new{Id=32,Definition=name,Placed=false,Column=-1,Row=-1}});
        }
        ActionWitness Reserved(int held)=>w with{Before=edit(w.Before,x=>Reserve(x,held)),After=edit(w.After,x=>Reserve(x,held))};
        var reserved=Reserved(3);var held=ReadCashRecruit(reserved);
        Test(held is {Reserved:3,Joined:false,Before:8,After:6,Population:2});
        if(held!=null){
            var pre=Changed(a,Hold);var end=Changed(b,Hold);
            Test(NativeRecruitment(reserved,held,pre,end));
            Test(RecruitLine(reserved,held)==null);
            const string annotated=line+" Queue reserved 3 at both observations. Unreserved population 5 -> 3.";
            Test(RecruitLine(Full(annotated),held)==true);
            Test(RecruitLine(Full(annotated),r)==false);
            foreach(var wrong in new[]{line,annotated+" extra",annotated.Replace("5 -> 3","8 -> 6"),
                annotated.Replace("reserved 3","reserved 2"),annotated+"\nUnreserved population 5 -> 3."})
                Test(RecruitLine(Full(wrong),held)==false);
            foreach(Action<JsonNode> error in new Action<JsonNode>[]{
                x=>City(Sim(x))["PopulationLedger"]!["Queued"]=0,x=>City(Sim(x))["PopulationLedger"]!["Invested"]=1000,
                x=>City(Sim(x))["Construction"]!["Items"]![0]!["Id"]=31,x=>City(Sim(x))["Construction"]!["Items"]![0]!["Row"]=3}){
                Test(!NativeRecruitment(reserved,held,Changed(pre,error),end));
                Test(!NativeRecruitment(reserved,held,pre,Changed(end,error)));
            }
        }
        Test(ReadCashRecruit(Reserved(7))==null);Test(ReadCashRecruit(Reserved(-1))==null);
        Test(ReadCashRecruit(Reserved(6)) is {Reserved:6});
        JsonNode Queued(JsonNode x)=>City(x)["ConstructionQueue"]![0]!;
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>Reserve(x,2),x=>City(x)["QueuedPopulation"]=1,x=>City(x)["QueuedPopulation"]=null,
            x=>City(x)["LiveMeasures"]!["QueuedPopulation"]=2,x=>City(x)["LiveMeasures"]!["InvestedPopulation"]=1,
            x=>Queued(x)["ConstructionId"]=31,x=>Queued(x)["Category"]="District",
            x=>Queued(x)["TargetTileIndex"]=20,x=>Queued(x)["QueueIndex"]=1,x=>Queued(x)["DefinitionName"]="LandUnit_Other"}){
            Test(ReadCashRecruit(reserved with{Before=edit(reserved.Before,change)})==null);
            Test(ReadCashRecruit(reserved with{After=edit(reserved.After,change)})==null);
        }
        Test(ReadCashRecruit(reserved with{Primary=edit(t,x=>Ticket(x)["ConstructionId"]=32)})==null);
    }
}