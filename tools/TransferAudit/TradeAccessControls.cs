using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void ImportControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Data(object x)=>JsonSerializer.SerializeToElement(x);
        J Frame(bool post){
            int h=post?1:0;string road=post?"Active":"None";
            var offer=new{ResourceType="Resource16",ResourceName="Luxury16",IsStrategic=false,AvailableCount=3,
                PurchasedCount=h,AffordableCount=2-h,SharedCount=0,IsSharedExchange=false,ReceivedCount=(int?)null,
                NativeDeliveredAccessCount=h,ExchangeRoadStatus=road,MoneyCost=10,MoneyCostExact=10,
                IncreaseTradeFailures="None",DecreaseTradeFailures=post?"None":"InvalidAmountSelected",FrozenAccesses=Array.Empty<int>(),
                ValidAccesses=post?new object[]{new{Value=1,ShortSupply=0,LeechedResources=0}}:[]};
            var external=new{IsLuxuryTradeAllowed=true,IsStrategicTradeAllowed=false,TradeFailureFlags="None",
                LuxuryCatalogVisible=true,HasSharedResourcesDescriptor=false,CurrentUpkeep=8.32m*h,CurrentUpkeepExact=8.32m*h,
                BaseUpkeepExact=0m,UpkeepPreviewExact=20.8m,IncreaseResourceUpkeep=8.32m,IncreaseResourceUpkeepExact=8.32m,
                DecreaseResourceUpkeep=0m,DecreaseResourceUpkeepExact=0m,BuyAllLuxuriesUpkeep=37.44m,BuyAllLuxuriesUpkeepExact=37.44m,
                RoadStatus=road,Offers=new[]{offer}};
            var link=new{OriginEmpireIndex=3,DestinationEmpireIndex=2,ResourceType="Resource16",ResourceName="Luxury16",
                IsSharedResource=false,IsPathIntercepted=false,IsLeeched=false,IsShortSupplied=false,TradeRoadStatus="Active",
                SetupCostExact=10m,TradedAccessCount=1,DeliveredAccessCount=1m,PartnerLinkUpkeepExact=8.32m};
            var peer=new{ViewerEmpireIndex=2,PartnerEmpireIndex=3};
            return Data(new{Meta=new{GameId="g",LoadId="l",Turn=10,EmpireIndex=2,IsAlive=true,NumberOfMajorEmpires=4,
                SeatObservationSequence=post?89:88,SandboxFrame=post?361:358,WorldWidth=76,WorldHeight=43,BridgeVersion="0.6.20"},
                UnavailableSections=Array.Empty<string>(),Diplomacy=new{MajorRelations=new[]{new{OtherEmpireIndex=3,
                    DiplomaticState="Peace",OtherIsAlive=true,IsFullyKnown=true,ViewerAccess=peer,Conflict=peer,ExternalTrade=external}},
                    TradeNetwork=new{ViewerEmpireIndex=2,ActiveTradeRoutes=post?new object[]{link}:[]}},
                Economy=new{MoneyStockExact=29-10*h,MoneyNetExact=post?4.93m:11.25m,TradeUpkeepExact=8.32m*h,
                    Resources=new[]{new{MapResourceName="Resource16",Name="Luxury16",IsStrategic=false,IsDiscovered=true,
                        TotalAccessCountExact=h,Receipt=new{Foreign=h}}}}});
        }
        J t=Data(new{ActionType="trade_resource",ActionId="a",OrderType="OrderSetTradeResourceAccessCount",Succeeded=true,
            IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
            FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()});
        var p=Data(new{otherEmpireIndex="3",resourceType="Resource16",count="1",
            quote="83AB245098807118F57111B0DE6A91B1BFA785BECE5BF262BD8B5F1C6DD0782D"});
        var arg=Data(new{empireId=3,count=1,op="buy",resource="Resource16"});
        var w=new ActionWitness(10,2,1,8,361,"trade_resource","OrderSetTradeResourceAccessCount",p,arg,
            Frame(false),Frame(true),"",null){Primary=t};
        IncreaseControls(check,edit,w);
        ClearedImportControls(check,edit,w);
        SuspendedImportControls(check,edit);
        static JsonNode Export(JsonNode n)=>n["Diplomacy"]!["MajorRelations"]![0]!["ExternalTrade"]!;
        static JsonNode Offer(JsonNode n)=>Export(n)["Offers"]![0]!;
        static JsonNode Path(JsonNode n)=>n["Diplomacy"]!["TradeNetwork"]!["ActiveTradeRoutes"]![0]!;
        var r=FirstImport(w);
        check(r is {Seller:3,Type:"Resource16",Quote:10,NetAfter:4.93m,LinkAfter:8.32m},"52.single");
        if(r==null)throw new InvalidDataException("Unverified control import");
        foreach(var (k,mut) in new (string,Action<JsonNode>)[]{
            ("turn",n=>n["Meta"]!["Turn"]=11),("tag",n=>n["Meta"]!["GameId"]="other"),
            ("seat",n=>n["Meta"]!["EmpireIndex"]=1),("clock",n=>n["Meta"]!["SeatObservationSequence"]=1),
            ("discovery",n=>n["Diplomacy"]!["MajorRelations"]![0]!["IsFullyKnown"]=false),
            ("wrongpeer",n=>n["Diplomacy"]!["MajorRelations"]![0]!["Conflict"]!["PartnerEmpireIndex"]=1),
            ("available",n=>Export(n)["LuxuryCatalogVisible"]=false),("receipt",n=>Offer(n)["PurchasedCount"]=0),
            ("missing",n=>Offer(n).AsObject().Remove("NativeDeliveredAccessCount")),
            ("paid",n=>Offer(n)["NativeDeliveredAccessCount"]=0),("frozen",n=>Offer(n)["FrozenAccesses"]!.AsArray().Add(1)),
            ("supply",n=>Offer(n)["ValidAccesses"]![0]!["ShortSupply"]=1),
            ("shared",n=>Offer(n)["IsSharedExchange"]=true),("road",n=>Offer(n)["ExchangeRoadStatus"]="Destroyed"),
            ("partner",n=>Path(n)["OriginEmpireIndex"]=1),("owner",n=>Path(n)["DestinationEmpireIndex"]=1),
            ("kind",n=>Path(n)["ResourceType"]="Resource27"),("name",n=>Path(n)["ResourceName"]="Luxury27"),
            ("charge",n=>Path(n)["SetupCostExact"]=11),("robbed",n=>Path(n)["IsLeeched"]=true),
            ("suspended",n=>Path(n)["TradeRoadStatus"]="Suspended"),("flag",n=>Path(n).AsObject().Remove("IsPathIntercepted")),
            ("upkeep",n=>Path(n)["PartnerLinkUpkeepExact"]=9.32m),
            ("twice",n=>n["Diplomacy"]!["TradeNetwork"]!["ActiveTradeRoutes"]!.AsArray().Add(Path(n).DeepClone())),
            ("cash",n=>n["Economy"]!["MoneyStockExact"]=18),
            ("resource",n=>n["Economy"]!["Resources"]![0]!["TotalAccessCountExact"]=2),
            ("foreign",n=>n["Economy"]!["Resources"]![0]!["Receipt"]!["Foreign"]=0)})
            check(FirstImport(w with{After=edit(w.After,mut)})==null,"52.post-"+k);
        foreach(var (k,mut) in new (string,Action<JsonNode>)[]{
            ("zero",n=>Offer(n).AsObject().Remove("NativeDeliveredAccessCount")),
            ("hidden",n=>Offer(n)["IsSharedExchange"]=true),("price",n=>Offer(n)["MoneyCostExact"]=11),
            ("window",n=>Export(n)["UpkeepPreviewExact"]=20.801m),("seller",n=>Export(n)["TradeFailureFlags"]="Closed"),
            ("active",n=>{Export(n)["RoadStatus"]="Active";Offer(n)["ExchangeRoadStatus"]="Active";})})
            check(FirstImport(w with{Before=edit(w.Before,mut)})==null,"52.pre-"+k);
        check(FirstImport(w with{Parameters=edit(p,n=>n["quote"]="old")})==null,"52.stamp");
        check(FirstImport(w with{Args=edit(arg,n=>n["count"]=2)})==null,"52.intent");
        check(FirstImport(w with{Primary=edit(t,n=>n["OrderResponse"]="Failure")})==null,"52.posting");
        var body=ImportFeedback(r,true);
        check(ShowsImport(body,r)==true && ShowsImport(ImportFeedback(r,false),r)==null,"52.feedback");
        foreach(var (s,x) in new[]{("seller=0","seller=1"),("Bought=0","Bought=1"),("Empire #3","Empire #1"),
            ("+11.25","+11.2"),("-8.32","-16.64"),("10 Money","9 Money"),("19.0","29.0"),("Luxury16","Luxury27")})
            check(ShowsImport(body.Replace(s,x),r)==false,"52.text-"+s);
        SimulationWitness Native(bool post){
            int f=post?361:358;
            return new(10,2,f,76,43,1000,Data(new{Seat=2,Frame=f+1,Balances=new{Money=post?19000:29000,EconomyRate=post?4930:11250}}),"test");
        }
        var first=Native(false);var last=Native(true);
        check(ImportTarget(w,first,last).State=="ContextOnly" && ImportTarget(w,first,last with{Frame=360}).State=="Unavailable","52.scope");
        foreach(string s in new[]{"Money","EconomyRate"})
            check(ImportTarget(w,first,last with{Actual=edit(last.Actual,n=>n["Balances"]![s]=1)}).State=="Mismatch","52.native-"+s);
        SimulationWitness Ledger(SimulationWitness s,bool post){
            int count=post?1000:0;
            return s with{Actual=edit(s.Actual,n=>{
                n["BuyerReadback"]=1;
                n["BuyerLedger"]=JsonSerializer.SerializeToNode(new[]{new{Buyer=2,Seller=3,
                    Items=new[]{new{Code="Resource16",Name="Luxury16",Licensed=count,Delivered=count,Own=count}}}});
            })};
        }
        var opening=Ledger(first,false);var closing=Ledger(last,true);
        check(ImportTarget(w,opening,closing).State=="Match","55.licenses");
        static JsonNode Link(JsonNode n)=>n["BuyerLedger"]![0]!;
        foreach(var k in new[]{"Licensed","Delivered","Own"}){
            check(ImportTarget(w,opening,closing with{Actual=edit(closing.Actual,n=>Link(n)["Items"]![0]![k]=0)}).State=="Mismatch","55.trade-"+k);
            check(ImportTarget(w,opening,closing with{Actual=edit(closing.Actual,n=>Link(n)["Items"]![0]!.AsObject().Remove(k))}).State=="Unavailable","55.missing-"+k);
        }
        foreach(var (k,mut) in new (string,Action<JsonNode>)[]{
            ("buyer",n=>Link(n)["Buyer"]=1),("seller",n=>Link(n)["Seller"]=1),
            ("type",n=>Link(n)["Items"]![0]!["Code"]="Resource27"),("name",n=>Link(n)["Items"]![0]!["Name"]="Luxury27"),
            ("twice",n=>n["BuyerLedger"]!.AsArray().Add(Link(n).DeepClone()))})
            check(ImportTarget(w,opening,closing with{Actual=edit(closing.Actual,mut)}).State=="Unavailable","55.binding-"+k);
        JsonNode Outgoing(int i)=>JsonSerializer.SerializeToNode(new{OriginEmpireIndex=2,DestinationEmpireIndex=3,
            ResourceType="Resource"+i,ResourceName="Luxury"+i,TradedAccessCount=1,DeliveredAccessCount=1,
            IsSharedResource=false,IsPathIntercepted=false,IsShortSupplied=false,IsLeeched=false,TradeRoadStatus="Active"})!;
        static JsonArray Book(JsonNode v)=>v["Diplomacy"]!["TradeNetwork"]!["ActiveTradeRoutes"]!.AsArray();
        J TwoWay(bool after)=>edit(Frame(after),n=>{
            n["Meta"]!["CapturedAtUtc"]=DateTimeOffset.UnixEpoch.AddSeconds(after?4:1);
            Export(n)["RoadStatus"]="Active";Offer(n)["ExchangeRoadStatus"]="Active";
            Book(n).Add(Outgoing(after?27:14));Book(n).Add(Outgoing(after?14:27));
        });
        var xfer=w with{Before=TwoWay(false),After=TwoWay(true)};
        check(FirstImport(xfer) is {Seller:3,Quote:10,Cash:29,CashAfter:19,Own:0,OwnAfter:1},"155.reverse");
        check(ImportTarget(xfer,opening,closing).State=="Match","155.direct-ledger");
        foreach(var (key,alter) in new (string,Action<JsonNode>)[]{
            ("missing",n=>Book(n).RemoveAt(0)),("unknown",n=>Book(n)[0]!["OriginEmpireIndex"]=-1),
            ("destination",n=>Book(n)[0]!["DestinationEmpireIndex"]=1),("repeat",n=>Book(n)[0]=Outgoing(27)),
            ("alias",n=>Book(n)[0]!["ResourceName"]="Luxury16"),("id",n=>Book(n)[0]!["ResourceType"]="Resource16"),
            ("stamp",n=>n["Meta"]!["CapturedAtUtc"]=DateTimeOffset.UnixEpoch.AddSeconds(6)),
            ("clock",n=>n["Meta"]!["CapturedAtUtc"]=null),("private",n=>n["Meta"]!["WorldSeed"]=2),
            ("quote",n=>Offer(n)["MoneyCostExact"]=12),("unbound",n=>Offer(n)["NativeDeliveredAccessCount"]=null),
            ("price",n=>n["Economy"]!["MoneyStockExact"]=27),("closed",n=>Offer(n)["ExchangeRoadStatus"]="None"),
            ("none",n=>{Offer(n)["ExchangeRoadStatus"]="None";Export(n)["RoadStatus"]="None";})})
            check(FirstImport(xfer with{Before=edit(xfer.Before,alter)})==null,"155.before-"+key);
        foreach(var (key,change) in new (string,Action<JsonNode>)[]{
            ("item",n=>n["ResourceType"]="Resource99"),("name",n=>n["ResourceName"]="Luxury99"),
            ("buy",n=>n["OriginEmpireIndex"]=3),("sell",n=>n["DestinationEmpireIndex"]=2),
            ("amount",n=>{n["DeliveredAccessCount"]=2;n["TradedAccessCount"]=2;}),
            ("supply",n=>n["IsShortSupplied"]=true),("shared",n=>n["IsSharedResource"]=true),
            ("intercept",n=>n["IsPathIntercepted"]=true),("leech",n=>n["IsLeeched"]=true),
            ("stopped",n=>n["TradeRoadStatus"]="Suspended"),("zero",n=>n["TradedAccessCount"]=0),
            ("missing",n=>n["DeliveredAccessCount"]=null)})
            check(FirstImport(xfer with{After=edit(xfer.After,n=>change(Book(n)[1]!))})==null,"155.after-"+key);
    }
}
