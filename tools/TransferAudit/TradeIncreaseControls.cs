using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void IncreaseControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit,ActionWitness seed)
    {
        static JsonNode Link(JsonNode n)=>n["Diplomacy"]!["MajorRelations"]![0]!["ExternalTrade"]!;
        static JsonNode Good(JsonNode n)=>Link(n)["Offers"]![0]!;
        static JsonArray Paths(JsonNode n)=>n["Diplomacy"]!["TradeNetwork"]!["ActiveTradeRoutes"]!.AsArray();
        static JsonNode Path(JsonNode n)=>Paths(n)[0]!;
        static JsonNode Resource(JsonNode n)=>n["Economy"]!["Resources"]![0]!;
        static JsonNode Entry(JsonNode n)=>n["BuyerLedger"]![0]!["Items"]![0]!;
        static J Data(object x)=>JsonSerializer.SerializeToElement(x);
        StrategicReceiptControls(check,edit);
        TradeAnnexControls(check,edit);
        J Frame(int qty)=>edit(seed.After,x=>{
            bool last=qty==5;
            var meta=x["Meta"]!;
            meta["SandboxFrame"]=last?361:358;
            meta["SeatObservationSequence"]=last?89:88;
            meta["CapturedAtUtc"]=DateTimeOffset.UnixEpoch.AddSeconds(last?4:1);
            var o=Good(x);
            o["AvailableCount"]=5;o["AffordableCount"]=5-qty;
            o["PurchasedCount"]=qty;o["NativeDeliveredAccessCount"]=qty;
            o["ValidAccesses"]![0]!["Value"]=qty;
            Path(x)["DeliveredAccessCount"]=qty;Path(x)["TradedAccessCount"]=qty;
            Resource(x)["TotalAccessCountExact"]=5+qty;Resource(x)["Receipt"]!["Foreign"]=2+qty;
            x["Economy"]!["MoneyStockExact"]=last?19:39;
        });
        J before=Frame(3),after=Frame(5);var left=before.At("Diplomacy.MajorRelations").EnumerateArray().First().P("ExternalTrade");
        var offer=left.List("Offers").First();
        string q=ImportAnnouncement(3,left,offer,5);
        var w=seed with{Before=before,After=after,Parameters=Data(new{otherEmpireIndex="3",resourceType="Resource16",count="5",quote=q}),
            Args=Data(new{empireId=3,count=5,op="buy",resource="Resource16"})};
        var inc=ReadIncrease(w)!;
        check(inc is {Previous:3,Target:5,Terms:{Cash:39,CashAfter:19,Quote:10,Own:8,OwnAfter:10}},"182.delta");
        check(FirstImport(w)==null && ReadIncrease(seed)==null,"182.disjoint");
        foreach(var (k,mut) in new (string,Action<JsonNode>)[]{
            ("wrong viewer",n=>n["Meta"]!["EmpireIndex"]=3),("wrong game",n=>n["Meta"]!["GameId"]="other"),
            ("load",n=>n["Meta"]!["LoadId"]="other"),("no clock",n=>n["Meta"]!["CapturedAtUtc"]=null),
            ("wrong seat",n=>n["Diplomacy"]!["TradeNetwork"]!["ViewerEmpireIndex"]=3),
            ("wrong branch",n=>n["Meta"]!["WorldSeed"]=10),("site",n=>n["Meta"]!["WorldHeight"]=4),
            ("hidden",n=>Link(n)["LuxuryCatalogVisible"]=false),("closed",n=>Link(n)["RoadStatus"]="None"),
            ("offer id",n=>Good(n)["ResourceType"]="Resource17"),("offer name",n=>Good(n)["ResourceName"]="Other"),
            ("upkeep",n=>Link(n)["CurrentUpkeepExact"]=3),("cost",n=>Good(n)["MoneyCostExact"]=5),
            ("estimated",n=>Good(n)["MoneyCostExact"]=null),("discount",n=>Good(n)["MoneyCost"]=12),
            ("shared",n=>Good(n)["SharedCount"]=1),("alternate",n=>Good(n)["ReceivedCount"]=5),
            ("valid",n=>Good(n)["ValidAccesses"]![0]!["Value"]=6),("short",n=>Good(n)["ValidAccesses"]![0]!["ShortSupply"]=1),
            ("no buyer",n=>Good(n).AsObject().Remove("NativeDeliveredAccessCount")),
            ("same",n=>Good(n)["PurchasedCount"]=0),("third party",n=>Path(n)["OriginEmpireIndex"]=1),
            ("wrong buyer",n=>Path(n)["DestinationEmpireIndex"]=1),("blocked",n=>Path(n)["IsPathIntercepted"]=true),
            ("leech",n=>Path(n)["IsLeeched"]=true),("other path",n=>Path(n)["ResourceType"]="Resource33"),
            ("purchased",n=>Path(n)["TradedAccessCount"]=1),("delivered",n=>Path(n)["DeliveredAccessCount"]=1),
            ("price",n=>Path(n)["SetupCostExact"]=9),("duplicate",n=>Paths(n).Add(Path(n).DeepClone())),
            ("funds",n=>n["Economy"]!["MoneyStockExact"]=29),("own",n=>Resource(n)["TotalAccessCountExact"]=9),
            ("imports",n=>Resource(n)["Receipt"]!["Foreign"]=6),("market",n=>Resource(n)["IsDiscovered"]=false),
            ("interference",n=>{var row=Path(n).DeepClone();row["OriginEmpireIndex"]=1;Paths(n).Add(row);})}){
            check(ReadIncrease(w with{Before=edit(before,mut)})==null,"182.pre-"+k);
            check(ReadIncrease(w with{After=edit(after,mut)})==null,"182.post-"+k);
        }
        check(ReadIncrease(w with{Parameters=edit(w.Parameters,n=>n["quote"]=ImportAnnouncement(3,left,offer,2))})==null,"182.wrong-quote");
        check(ReadIncrease(w with{Args=edit(w.Args,n=>n["count"]=2)})==null,"182.add-not-total");
        check(ReadIncrease(w with{Primary=edit(w.Primary,n=>n["Succeeded"]=false)})==null,"182.reject");
        check(ReadIncrease(w with{Before=edit(before,n=>n["Meta"]!["SeatObservationSequence"]=90)})==null,"182.old-observation");
        check(ReadIncrease(w with{Before=edit(before,n=>n["Meta"]!["CapturedAtUtc"]=DateTimeOffset.UnixEpoch.AddSeconds(4))})==null,"182.same-clock");
        string historical=IncreaseLine(inc,false);string detail=IncreaseLine(inc,true);
        check(ShowsIncrease(historical,inc) && ShowsIncrease(detail+"\r\n- **Updated this turn** Money=19",inc),"182.receipts");
        foreach(var (a,b) in new[]{("Empire #3","Empire #0"),("3->5","3->6"),("seller=3","seller=5"),
            ("Resource16","Resource02"),("8 -> 10","8 -> 9"),("Added 2","Added 5"),("@ 10","@ 3"),("20 Money","50 Money"),
            ("39.0","39.5"),("19.0","29.5"),("-8.32","-4.16")})
            check(!ShowsIncrease(detail.Replace(a,b),inc),"182.text-"+a);
        check(!ShowsIncrease(historical+"\n"+detail,inc),"182.twice");
        SimulationWitness Native(bool final){
            int f=final?361:358;int n=final?5000:3000;
            return new(10,2,f,76,43,1000,Data(new{Seat=2,Frame=f+1,Balances=new{Money=final?19000:39000,EconomyRate=4930},
                BuyerReadback=1,BuyerLedger=new[]{new{Buyer=2,Seller=3,Items=new[]{new{Code="Resource16",Name="Luxury16",
                    Licensed=n,Delivered=n,Own=5000+n}}}}}),"test");
        }
        var x=Native(false);var y=Native(true);
        check(IncreaseTarget(w,x,y).State=="Match","182.native");
        foreach(var key in new[]{"Licensed","Delivered","Own"}){
            check(IncreaseTarget(w,x with{Actual=edit(x.Actual,n=>Entry(n)[key]=999)},y).State=="Mismatch","182.before-"+key);
            check(IncreaseTarget(w,x,y with{Actual=edit(y.Actual,n=>Entry(n)[key]=999)}).State=="Mismatch","182.after-"+key);
            check(IncreaseTarget(w,x,y with{Actual=edit(y.Actual,n=>Entry(n).AsObject().Remove(key))}).State=="Unavailable","182.missing-"+key);
        }
        check(IncreaseTarget(w,x,y with{Actual=edit(y.Actual,n=>n["BuyerReadback"]=0)}).State=="ContextOnly","182.no-channel");
        check(IncreaseTarget(w,x,y with{Frame=362}).State=="Unavailable","182.late");
    }
}
