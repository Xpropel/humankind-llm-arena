using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void ClearedImportControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit,ActionWitness seed)
    {
        J Data(object o)=>JsonSerializer.SerializeToElement(o);
        static JsonNode Relation(JsonNode n)=>n["Diplomacy"]!["MajorRelations"]![0]!;
        static JsonNode Offer(JsonNode n)=>Relation(n)["ExternalTrade"]!["Offers"]![0]!;
        static JsonArray Routes(JsonNode n)=>n["Diplomacy"]!["TradeNetwork"]!["ActiveTradeRoutes"]!.AsArray();
        static JsonNode Item(JsonNode n)=>n["Economy"]!["Resources"]![0]!;
        var start=DateTimeOffset.UnixEpoch.AddDays(9);
        J Frame(bool final)=>edit(final?seed.Before:seed.After,n=>{
            var m=n["Meta"]!;var e=n["Economy"]!;
            m["EmpireGuid"]=22;m["WorldSeed"]=null;m["WorldWrap"]=false;
            m["SeatObservationSequence"]=final?89:88;m["SandboxFrame"]=final?361:358;
            m["CapturedAtUtc"]=start.AddSeconds(final?9:4);
            e["FixedPointScale"]=1000;e["MoneyStockRaw"]=19000;e["MoneyStock"]=19;e["MoneyStockExact"]=19;
            e["MoneyNet"]=e["MoneyNetExact"]!.DeepClone();e["TradeUpkeep"]=e["TradeUpkeepExact"]!.DeepClone();
            var item=Item(n);item["HasAppeared"]=true;item["IsResourceUnlocked"]=true;
            item["HaveGodAccess"]=false;item["TotalAccessCount"]=final?0:1;
        });
        var pre=Frame(false);var post=Frame(true);
        var link=Peer(pre,2,3).P("ExternalTrade");
        string quote=ImportAnnouncement(3,link,link.List("Offers").Single(),0);
        var proof=Data(new{GameId="g",LoadId="l",Turn=10,ViewerEmpireIndex=2,OtherEmpireIndex=3,ActionId="a",
            ResourceType="Resource16",ResourceName="Luxury16",ReviewedQuote=quote,PreviousPurchasedCount=1,PurchasedCount=0});
        var tx=edit(seed.Primary,n=>{n["OutcomeKind"]=1;n["ObservedLicenseChange"]=JsonNode.Parse(proof.GetRawText());});
        var w=seed with{Before=pre,After=post,Primary=tx,
            Parameters=Data(new{otherEmpireIndex="3",resourceType="Resource16",count="0",quote}),
            Args=Data(new{op="reduce",resource="Resource16",empireId=3,count=0})};
        int checks=0;
        void Test(bool value)=>check(value,"254.release-"+(++checks));
        var clear=ClearedImport(w);
        Test(clear is {Previous:1,Target:0,Terms:{Cash:19,CashAfter:19,Own:1,OwnAfter:0}});
        if(clear==null)throw new InvalidDataException("Clearance positive control");
        Test(FirstImport(w)==null && ReadIncrease(w)==null && ClearedImport(seed)==null);
        foreach(var change in new Action<JsonNode>[]{
            n=>n["Meta"]!["WorldSeed"]=1,n=>n["Meta"]!["IsAlive"]=false,n=>n["Meta"]!["WorldWrap"]=true,
            n=>n["Meta"]!["EmpireIndex"]=1,n=>n["Meta"]!["LoadId"]="else",n=>n["Meta"]!["GameId"]="else",
            n=>n["Meta"]!["EmpireGuid"]=33,n=>n["Meta"]!["BridgeVersion"]="legacy",
            n=>n["Meta"]!.AsObject().Remove("CapturedAtUtc"),n=>n["UnavailableSections"]!.AsArray().Add("Economy"),
            n=>Relation(n)["ViewerAccess"]!["PartnerEmpireIndex"]=1,n=>Relation(n)["IsFullyKnown"]=false,
            n=>Relation(n)["ExternalTrade"]!["LuxuryCatalogVisible"]=false,n=>Relation(n)["OtherIsAlive"]=false,
            n=>Offer(n)["ResourceName"]="Other",n=>Offer(n)["ResourceType"]="Resource99",n=>Offer(n)["SharedCount"]=1,
            n=>Offer(n)["IsSharedExchange"]=true,n=>Offer(n)["ReceivedCount"]=0,n=>Offer(n)["NativeDeliveredAccessCount"]=null,
            n=>Offer(n)["NativeDeliveredAccessCount"]=-1,n=>Offer(n)["FrozenAccesses"]!.AsArray().Add(new JsonObject()),
            n=>Relation(n)["ExternalTrade"]!["Offers"]!.AsArray().Add(Offer(n).DeepClone()),
            n=>n["Economy"]!["Resources"]!.AsArray().Add(Item(n).DeepClone()),
            n=>Item(n)["IsDiscovered"]=false,n=>Item(n)["HaveGodAccess"]=true,n=>Item(n)["Receipt"]!["Foreign"]=9,
            n=>Item(n)["TotalAccessCountExact"]=4,n=>n["Economy"]!["MoneyStockRaw"]=19100,
            n=>n["Economy"]!["MoneyNet"]=23,n=>n["Economy"]!["TradeUpkeep"]=-1,
            n=>n["Diplomacy"]!["TradeNetwork"]!["ViewerEmpireIndex"]=1}){
            Test(ClearedImport(w with{Before=edit(pre,change)})==null);
            Test(ClearedImport(w with{After=edit(post,change)})==null);
        }
        foreach(var change in new Action<JsonNode>[]{
            n=>Routes(n)[0]!["TradedAccessCount"]=2,n=>Routes(n)[0]!["DeliveredAccessCount"]=0,
            n=>Routes(n)[0]!["IsSharedResource"]=true,n=>Routes(n)[0]!["IsPathIntercepted"]=true,
            n=>Routes(n)[0]!["OriginEmpireIndex"]=0,n=>Routes(n)[0]!["ResourceName"]="Else",
            n=>Routes(n).Add(Routes(n)[0]!.DeepClone()),n=>Offer(n)["DecreaseTradeFailures"]="NoneUnknown",
            n=>Offer(n)["ValidAccesses"]![0]!["LeechedResources"]=1,n=>Offer(n)["ValidAccesses"]![0]!["ShortSupply"]=1})
            Test(ClearedImport(w with{Before=edit(pre,change)})==null);
        Test(ClearedImport(w with{After=edit(post,n=>Routes(n).Add(JsonNode.Parse(pre.At("Diplomacy.TradeNetwork").List("ActiveTradeRoutes").Single().GetRawText())))})==null);
        foreach(string key in proof.EnumerateObject().Select(z=>z.Name))
            Test(ClearedImport(w with{Primary=edit(tx,n=>n["ObservedLicenseChange"]![key]=null)})==null);
        Test(ClearedImport(w with{Primary=edit(tx,n=>n["ObservedBuyout"]=new JsonObject())})==null);
        Test(ClearedImport(w with{Args=edit(w.Args,n=>n["op"]="buy")})==null);
        Test(ClearedImport(w with{Parameters=edit(w.Parameters,n=>n["count"]="1")})==null);
        Test(ClearedImport(w with{Parameters=edit(w.Parameters,n=>n["quote"]="else")})==null);
        string message=IncreaseLine(clear,false)+" License reduction yields 0% refund (B12).";
        string? Receipt(string text,bool changed=false){
            var body=w with{Body=text,Primary=edit(tx,n=>n["VerificationMessage"]=text["SUCCESS: ".Length..])};
            var tool=Data(new {ToolName="trade_buy",ToolCallId="a",ReceiptId="test",OrderRows=1,Turn=10,EmpireIndex=2,Round=8,
                Succeeded=true,PendingVerification=false,VerifiedActions=1,ArgumentsJson=w.Args.GetRawText(),
                Delivery=new {Schema=1,BodyChars=text.Length,BodySha256=Digest(text),InputFrame=358,ReturnedFrame=361,
                    InputObservation=88,ReturnedObservation=changed?90:89,InputCapturedAtUtc=start.AddSeconds(4),
                    ReturnedCapturedAtUtc=start.AddSeconds(9)}});
            return ClearedFeedback(body,tool,clear);
        }
        Test(Receipt(message)=="Match");
        Test(Receipt(message.Replace("seller=1 -> 0","seller=1 -> unknown"))=="SellerDeliveryNotReported");
        Test(Receipt(message,true)==null);
        foreach(string bad in new[]{message.Replace("1->0","1->1"),message.Replace("seller=1","seller=0"),message+" ",
            message.Replace("0% refund","10% refund"),message.Replace("Resource16","Resource17"),message.Replace("19.0","17.0"),
            message+" MoneyBreakdownShifts=[]",message+"\n"+message})
            Test(Receipt(bad)==null);
        SimulationWitness Native(bool final,int? amount=null){
            int f=final?361:358,n=final?0:1000;
            var sim=Data(new{Seat=2,Frame=f+1,Balances=new{Money=19000,EconomyRate=final?11250:4930},BuyerReadback=1,
                BuyerLedger=new[]{new{Seller=3,Buyer=2,Items=new[]{new{Code="Resource16",Name="Luxury16",
                    Licensed=n,Delivered=amount??n,Own=n}}}}});
            var snapshot=Data(new{Game="g",Load="l",Turn=10,Frame=f,One=1000,Tiles=76*43,DetailSchema=3,
                BeganUtc=start.AddSeconds(final?6:1),Utc=start.AddSeconds(final?7:2),Seats=new[]{new{Seat=2,Simulation=sim}}});
            return new(10,2,f,76,43,1000,sim,Digest(sim.GetRawText()),snapshot);
        }
        var x=Native(false);var y=Native(true);
        Test(ClearedTarget(w,x,y).State=="Match");
        Test(ClearedTarget(w,x,Native(true,1000)).State=="Mismatch");
        Test(ClearedTarget(w,x,y with{Frame=362}).State=="Unavailable");
        Test(ClearedTarget(w,x,y with{Snapshot=edit(y.Snapshot,n=>n["Utc"]=start.AddSeconds(10))}).State=="Unavailable");
        Test(ClearedTarget(w,x,y with{NativeSha256=x.NativeSha256}).State=="Unavailable");
        Test(ClearedTarget(w,x,y with{Snapshot=edit(y.Snapshot,n=>n["BeganUtc"]=start.AddSeconds(4))}).State=="Unavailable");
        Test(ClearedTarget(w,x,y with{Snapshot=edit(y.Snapshot,n=>n["BeganUtc"]=start.AddSeconds(4).AddTicks(1))}).State=="Match");
        var conflict=edit(y.Actual,n=>n["BuyerLedger"]![0]!["Items"]!.AsArray().Add(
            new JsonObject{["Code"]="Resource15",["Name"]="Luxury15",["Licensed"]=1000,["Delivered"]=1000}));
        Test(ClearedTarget(w,x,y with{Actual=conflict,NativeSha256=Digest(conflict.GetRawText()),
            Snapshot=edit(y.Snapshot,n=>n["Seats"]![0]!["Simulation"]=JsonNode.Parse(conflict.GetRawText()))}).State=="Unavailable");
    }
}
