using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void CampAssetControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        int count=0;
        void Test(bool result)=>check(result,"236.camp-extension."+(++count));
        J Data(object source)=>JsonSerializer.SerializeToElement(source);
        const string item="Extension_Coast",native="OrderBuyoutAvailableConstruction",action="buyout_available_construction";
        object? nil=null;
        J View(bool first){
            var m=new{GameId="game",LoadId="load",BridgeVersion="0.6.20",WorldWidth=10,WorldHeight=4,WorldWrap=true,
                EmpireIndex=1,Turn=9,IsAlive=true,WorldSeed=nil,SandboxFrame=first?40:43,SeatObservationSequence=first?2:3,
                CapturedAtUtc=first?"2026-12-15T12:00:00Z":"2026-12-15T12:00:02Z"};
            var place=new{TileIndex=15,Column=5,Row=1,TerritoryIndex=7,OverbuiltDistrictDefinitionName=nil};
            var option=new{Category="ExtensionDistrict",IsPositionable=true,IsAvailable=true,FailureFlags="None",FullFailureFlags="None",
                DefinitionName=item,CanAffordInfluenceBuyout=true,ValidPlacementTilesTruncated=false,ValidPlacementTilesTotalCount=1,
                ValidPlacementTiles=new[]{place},MoneyInstantExact=0,InfluenceInstantExact=0,PopulationInstantExact=0,
                OrderInfluenceBuyoutExact=12,InfluenceTotalExact=12,BuyoutInfluenceExact=12};
            var built=new{TileIndex=15,Column=5,Row=1,DefinitionName=item,DistrictType="Extension",InactiveFlags="None",
                ExtractResource=false,DistrictGuid=88};
            var camp=new{SettlementGuid=77,Status="Camp",TileIndex=14,Column=4,Row=1,ObservedConstructionQueueLength=0,
                ConstructionQueue=Array.Empty<object>(),Districts=first?Array.Empty<object>():new object[]{built},
                AvailableConstructions=first?new object[]{option}:Array.Empty<object>()};
            var tile=new{TileIndex=15,Column=5,Row=1,TerritoryIndex=7,VisibilityState="LiveVisible",
                DistrictName=first?"":item,VisibleDistrictGuid=first?nil:88};
            var area=new{TerritoryIndex=7,SettlementGuid=77,SettlementCenterTileIndex=14,OwnerEmpireIndex=1};
            var map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{tile},ExploredTerritories=new[]{area}};
            var economy=new{FixedPointScale=1000,MoneyStockRaw=10000,MoneyStockExact=10,
                InfluenceStockRaw=first?12854:854,InfluenceStockExact=first?12.854m:0.854m};
            return Data(new{Meta=m,UnavailableSections=Array.Empty<string>(),Map=map,Settlements=new[]{camp},Economy=economy});
        }
        var proof=new{ActionId="token",OrderType=native,SettlementGuid=77,ConstructionId=72,DefinitionName=item,
            GameId="game",LoadId="load",Turn=9,ViewerEmpireIndex=1,OrderCurrencyType="Influence",HasBeenBuyWith="Influence",
            TileIndex=15,MoneyPaidExact=0,InfluencePaidExact=12,Completed=true,HasBeenBoughtOut=true,FailureFlags="None",
            Project=nil,PopulationInvested=nil,CompletionPopulationInvestedExact=nil,CompletionMoneyPaidExact=nil};
        var ticket=Data(new{ActionId="token",ActionType=action,OrderType=native,OrderResponse="Valid",PostOrderResponse="Valid",
            PostOrderResponseValue=1,IsTimeout=false,Succeeded=true,EngineFailureFlags=nil,FailureCode=nil,ObservedBuyout=proof,OutcomeKind=1});
        var args=Data(new{mode="influence",cityId="77",available=true,item,x=5,y=1});
        var command=Data(new{settlementGuid="77",currency="Influence",constructibleName=item,tileIndex="15"});
        const string header="SUCCESS: Native completion confirmed for Extension_Coast in settlement 77 using Influence. Native payment 0 Money, 12 Influence.";
        const string detail="Own campId=77 F40 -> F43 | Extension (5,1) Extension_Coast districtId=88 | Completed constructionId=72 | Observed influence 12.854 -> 0.854, money 10 -> 10.";
        const string update="- **Updated this turn** Influence=0.854";
        string body=string.Join("\n",header,detail,update);
        var w=new ActionWitness(9,1,1,3,43,action,native,command,args,View(true),View(false),body,null){Primary=ticket};
        var asset=CampOrder(w);
        Test(asset!=null);
        if(asset==null)return;
        Test(CampBody(w,asset)==true);
        Test(CampBody(w with{Body=body.Replace("\n","\r\n")},asset)==true);
        Test(CampBody(w with{Body=header+"\n"+update},asset)==null);
        foreach(string key in new[]{"12 Influence","0 Money","77 using","districtId=88","F40","F43","(5,1)","12.854","money 10","constructionId=72","Influence=0.854"})
            Test(CampBody(w with{Body=body.Replace(key,"altered")},asset)==false);
        foreach(string addition in new[]{detail,header,update,"Observed influence 0 -> 1","Native payment 54 Influence."})
            Test(CampBody(w with{Body=body+"\n"+addition},asset)==false);
        foreach(Action<JsonNode> mutation in new Action<JsonNode>[]{
            z=>z["IsTimeout"]=true,z=>z["ActionId"]="different",z=>z["PostOrderResponseValue"]=0,z=>z["OutcomeKind"]=0,
            z=>z["ObservedBuyout"]!["TileIndex"]=25,z=>z["ObservedBuyout"]!["MoneyPaidExact"]=null,
            z=>z["ObservedBuyout"]!["InfluencePaidExact"]=14,z=>z["ObservedBuyout"]!["CompletionMoneyPaidExact"]=0,
            z=>z["ObservedBuyout"]!["ConstructionId"]=0,z=>z["ObservedBuyout"]!["ViewerEmpireIndex"]=0,
            z=>z["ObservedBuyout"]!["HasBeenBoughtOut"]=false,z=>z["ObservedBuyout"]!["Turn"]=8,
            z=>z["ObservedBuyout"]!["OrderCurrencyType"]="Money"})
            Test(CampOrder(w with{Primary=edit(ticket,mutation)})==null);
        foreach(string key in new[]{"x","y","available","mode","cityId","item"})
            Test(CampOrder(w with{Args=edit(args,z=>z[key]=null)})==null);
        foreach(string key in new[]{"currency","settlementGuid","tileIndex","constructibleName"})
            Test(CampOrder(w with{Parameters=edit(command,z=>z[key]=null)})==null);
        JsonNode Site(JsonNode z)=>z["Settlements"]![0]!;
        JsonNode Hex(JsonNode z)=>z["Map"]!["ExploredHexTiles"]![0]!;
        JsonNode Menu(JsonNode z)=>Site(z)["AvailableConstructions"]![0]!;
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            z=>z["Meta"]!["EmpireIndex"]=0,z=>z["Meta"]!["WorldSeed"]=42,z=>z["Meta"]!["LoadId"]="X",
            z=>z["Meta"]!["Turn"]=10,z=>z["Meta"]!["GameId"]="X",z=>z["Meta"]!["CapturedAtUtc"]=null,
            z=>z["Meta"]!["SeatObservationSequence"]=0,z=>z["Economy"]!["MoneyStockRaw"]=null,
            z=>z["Economy"]!["InfluenceStockRaw"]=20000,z=>Site(z)["Status"]="City",z=>Site(z)["TileIndex"]=4,
            z=>Site(z)["ObservedConstructionQueueLength"]=1,z=>Site(z)["ConstructionQueue"]=null,
            z=>Hex(z)["VisibilityState"]="ExploredFogged",z=>Hex(z)["VisibleDistrictGuid"]=43,
            z=>z["Map"]!["ExploredTerritories"]![0]!["OwnerEmpireIndex"]=0,
            z=>z["Map"]!["ExploredHexTiles"]!.AsArray().Add(Hex(z).DeepClone())}){
            Test(CampOrder(w with{Before=edit(w.Before,change)})==null);
            Test(CampOrder(w with{After=edit(w.After,change)})==null);
        }
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            z=>Menu(z)["ValidPlacementTilesTruncated"]=true,z=>Menu(z)["OrderInfluenceBuyoutExact"]=13,
            z=>Menu(z)["ValidPlacementTiles"]![0]!["OverbuiltDistrictDefinitionName"]="Other",
            z=>Menu(z)["ValidPlacementTiles"]![0]!["TileIndex"]=4,z=>Menu(z)["IsAvailable"]=false})
            Test(CampOrder(w with{Before=edit(w.Before,change)})==null);
        foreach(string key in new[]{"DefinitionName","DistrictGuid","InactiveFlags","TileIndex","ExtractResource","DistrictType"})
            Test(CampOrder(w with{After=edit(w.After,z=>Site(z)["Districts"]![0]![key]=null)})==null);
        SimulationWitness Native(bool first){
            var city=new{Id=77,Column=4,Row=1,Status="Camp",Land=new{Territories=new[]{7},ReverseLinks=true},
                Construction=new{Count=0,Items=Array.Empty<object>()}};
            var value=Data(new{Seat=1,Frame=first?41:44,EconomicReadback=1,RegionReadback=1,Settlements=new[]{city},
                Balances=new{Money=10000,Influence=first?12854:854}});
            return new(9,1,first?40:43,10,4,1000,value,Digest(value.GetRawText()));
        }
        var a=Native(true);var b=Native(false);
        Test(CampLedgerPair(w,asset,a,b));
        Test(!CampLedgerPair(w,asset,b,a));
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            z=>z["Frame"]=999,z=>z["Seat"]=0,z=>z["RegionReadback"]=0,z=>z["EconomicReadback"]=0,
            z=>z["Balances"]!["Money"]=0,z=>z["Balances"]!["Influence"]=200,
            z=>Site(z)["Land"]!["Territories"]![0]=1,z=>Site(z)["Land"]!["ReverseLinks"]=false,
            z=>Site(z)["Construction"]!["Items"]=null,z=>Site(z)["Id"]=25,z=>Site(z)["Status"]="City"}){
            Test(!CampLedgerPair(w,asset,a with{Actual=edit(a.Actual,change)},b));
            Test(!CampLedgerPair(w,asset,a,b with{Actual=edit(b.Actual,change)}));
        }
    }
}
