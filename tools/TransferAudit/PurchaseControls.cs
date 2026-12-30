using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void PurchaseControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Make(object x)=>JsonSerializer.SerializeToElement(x);
        var head=new{QueueIndex=0,ConstructionId=5,DefinitionName="Extension_Base_Industry",LocalizedName="Makers Quarter",
            TargetTileIndex=2024,TargetColumn=48,TargetRow=26};
        J[] repeated=[Make(head),Make(head with{QueueIndex=3,ConstructionId=8,TargetTileIndex=2099,TargetColumn=47,TargetRow=27})];
        var cmd=new{settlementGuid="736",currency="Money",constructionIndex="0",constructionId="5"};
        var submitted=new{cityId="736",mode="money",index=0,item=head.DefinitionName};
        bool Select(object arg,object? op=null)=>CashSelection(Make(arg),Make(op??cmd),repeated,head.DefinitionName,"5",2024);
        check(Select(submitted) && Select(new{submitted.cityId,submitted.mode,index=0}) &&
            Select(new{submitted.cityId,submitted.mode,submitted.item,x=48,y=26}) &&
            Select(submitted with{item=head.LocalizedName}),"29.cash-duplicate-head-by-name-and-index");
        check(!Select(submitted with{index=3}) && !Select(submitted with{item="Extension_Base_Food"}) &&
            !Select(new{submitted.cityId,submitted.mode,submitted.item}) && !Select(new{submitted.cityId,submitted.mode}) &&
            !Select(new{submitted.cityId,submitted.mode,submitted.item,index=0,x=47,y=27}) &&
            !Select(new{submitted.cityId,submitted.mode,submitted.item,index=0,x=48}) &&
            !Select(new{submitted.cityId,submitted.mode,index=0,x=48,y=26}) &&
            !Select(new{submitted.cityId,submitted.mode,index=0,item=(string?)null}) &&
            !Select(new{submitted.cityId,submitted.mode,index="0",submitted.item}) &&
            !Select(new{submitted.cityId,submitted.mode,available=true,index=0,submitted.item}) &&
            !Select(new{submitted.cityId,submitted.mode,index=0,submitted.item,constructionId="8"}) &&
            !Select(submitted,cmd with{constructionId="8"}) && !Select(submitted,cmd with{constructionIndex="3"}),
            "29.cash-conflicting-selectors");
        const string name="Infrastructure_Harbour_Family01_01";
        const string type="buyout_available_construction",order="OrderBuyoutAvailableConstruction";
        J View(bool after)=>Make(new{
            Meta=new{Turn=94,EmpireIndex=1,SandboxFrame=after?181:178,GameId="g",LoadId="l",WorldWidth=76,WorldHeight=48},
            Economy=new{FixedPointScale=1000,MoneyStockRaw=after?306470:621470,MoneyStockExact=after?306.47m:621.47m},
            Settlements=new[]{new{SettlementGuid=949,Status="City",TileIndex=1411,Column=43,Row=18,ObservedConstructionQueueLength=1,
                ConstructionQueue=new[]{new{QueueIndex=0,ConstructionId=671,DefinitionName="Project",Presentation=new{FailureFlags="None",Frozen=false,
                    MoneyAllowed=false,PopulationAllowed=false,InfluenceAllowed=false},TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1}},
                AvailableConstructions=new[]{new{DefinitionName=name,Category="SettlementImprovement",IsPositionable=false}},
                BuiltInfrastructuresObserved=true,BuiltInfrastructures=after?new[]{new{DefinitionName=name}}:[]}}});
        var ticket=Make(new{ActionType=type,ActionId="cash",OrderType=order,Succeeded=true,IsTimeout=false,OrderResponse="Valid",
            PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>(),
            ObservedBuyout=new{ActionId="cash",GameId="g",LoadId="l",ViewerEmpireIndex=1,Turn=94,SettlementGuid=949,
                ConstructionId=673,DefinitionName=name,OrderType=order,OrderCurrencyType="Money",HasBeenBuyWith="Money",
                MoneyPaidExact=315,InfluencePaidExact=0,HasBeenBoughtOut=true,Completed=true,FailureFlags="None"}});
        var w=new ActionWitness(94,1,1,11,181,type,order,Make(new{settlementGuid="949",currency="Money",constructibleName=name}),
            Make(new{available=true,cityId="949",item=name,mode="money"}),View(false),View(true),"",null){Primary=ticket};
        var c=CashEvidence(w,ticket);
        check(c!=null && c.Paid==315 && c.Before==621.47m && c.After==306.47m && VisiblePurchase(c,w.After),"29.cash-and-added-infrastructure");
        if(c==null)return;
        bool Good(Action<JsonNode> change)=>CashEvidence(w,edit(ticket,n=>change(n["ObservedBuyout"]!)))!=null;
        check(!Good(n=>n["ViewerEmpireIndex"]=2) && !Good(n=>n["ActionId"]="duplicate") &&
            !Good(n=>n["Turn"]=93) && !Good(n=>n["LoadId"]="old") && !Good(n=>n["SettlementGuid"]=946) &&
            !Good(n=>n["Completed"]=false) && !Good(n=>n["MoneyPaidExact"]=null) && !Good(n=>n["InfluencePaidExact"]=3) &&
            !Good(n=>n["CompletionMoneyPaidExact"]=4) && !Good(n=>n["ConstructionId"]=671),"29.payment-bindings");
        check(!VisiblePurchase(c with{First=c.Last},w.After) && !VisiblePurchase(c with{Last=c.First},w.After) &&
            !VisiblePurchase(c with{Last=edit(c.Last,n=>n["BuiltInfrastructuresObserved"]=false)},w.After) &&
            CashEvidence(w with{After=edit(w.After,n=>n["Economy"]!["MoneyStockRaw"]=306471)},ticket)==null &&
            CashEvidence(w with{After=edit(w.After,n=>n["Settlements"]![0]!["ConstructionQueue"]![0]!["ConstructionId"]=22)},ticket)==null,
            "29.stale-and-ambiguous-city");
        const string body="SUCCESS: Native completion confirmed for Infrastructure_Harbour_Family01_01 in settlement 949 using Money. Native payment 315 Money, 0 Influence. Later cityId=949 F181 | Head [0] Project Flags=None Frozen=False.\n- **Updated this turn** Money=306.47";
        check(PurchaseText(body,c,181) && !PurchaseText(body,c,182) &&
            new[]{"315 Money","0 Influence","Head [0]","Project","306.47","settlement 949","949 F181",name}.All(s=>!PurchaseText(body.Replace(s,"X"),c,181)) &&
            !PurchaseText(body+"\n- **Updated this turn** Money=306.47",c,181),"29.exact-payment-head-and-later-funds");
        var whole=c with{After=10m,Last=edit(c.Last,n=>{
            var row=n["ConstructionQueue"]![0]!;
            row["BuyoutMoneyExact"]=186;
            row["Presentation"]!["MoneyAllowed"]=true;
            row["Presentation"]!["MoneyAffordable"]=false;})};
        var text=body.Replace("Frozen=False.","Frozen=False MoneyPrice=186 MoneyAffordable=False Treasury=10.0.")
            .Replace("Money=306.47","Money=10");
        check(PurchaseText(text,whole,181),"32.whole-treasury");
        foreach(var value in new[]{"9.9","11.0","10","10.00","10e0","10.0 Treasury=10.0"})
            check(!PurchaseText(text.Replace("Treasury=10.0","Treasury="+value),whole,181),"32.treasury-"+value);
        check(!PurchaseText(text.Replace("Money=10","Money=9"),whole,181) &&
            !PurchaseText(text.Replace("Money=10","Money=10, Money=10"),whole,181),"32.treasury-ledger");
        check(PurchaseText(text.Replace("10.0.","10.007.").Replace("Money=10","Money=10.007"),whole with{After=10.007m},181),
            "32.fractional-stock");
        var map=Make(new{Meta=new{WorldWidth=76,WorldHeight=48},Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{
            new{Column=6,Row=8,TileIndex=614,DistrictName="Extension_Base_Science",VisibleDistrictGuid=4844,VisibilityState="LiveVisible"}}}});
        J Cell(string key)=>Make(new{Districts=new[]{new{Column=6,Row=8,TileIndex=614,DistrictGuid=4844,DefinitionName=key}}});
        var science=c with{Tile=614,Item="Extension_Base_Science",First=Cell("Exploitation"),Last=Cell("Extension_Base_Science")};
        check(VisiblePurchase(science,map) && !VisiblePurchase(science with{First=science.Last},map) &&
            !VisiblePurchase(science,edit(map,n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="Detected")) &&
            !VisiblePurchase(science,edit(map,n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibleDistrictGuid"]=38)) &&
            !VisiblePurchase(science with{Tile=615},map),"29.confirm-district-on-purchased-cell");
        var blank=Make(new{Districts=Array.Empty<object>(),TileIndex=603});
        var empty=Make(new{Meta=new{EmpireIndex=0,WorldWidth=76,WorldHeight=48,SandboxFrame=178,Turn=9,SeatObservationSequence=7,GameId="a",LoadId="b"},
            UnavailableSections=Array.Empty<string>(),Map=new{HexTilesIncluded=true,
            ExploredTerritories=new[]{new{TerritoryIndex=1,OwnerEmpireIndex=0,SettlementGuid=949,SettlementCenterTileIndex=603}},
            ExploredHexTiles=new[]{new{Column=6,Row=8,TileIndex=614,DistrictName="",VisibleDistrictGuid=(ulong?)null,TerritoryIndex=1,VisibilityState="LiveVisible"}}}});
        var full=edit(empty,n=>{
            n["Meta"]!["SandboxFrame"]=181;n["Meta"]!["SeatObservationSequence"]=8;
            var h=n["Map"]!["ExploredHexTiles"]![0]!;h["DistrictName"]=science.Item;h["VisibleDistrictGuid"]=4844;
        });
        var placed=science with{City="949",Construction="17",Queued=true,First=blank,Last=edit(science.Last,n=>{
            n["ConstructionQueue"]=JsonSerializer.SerializeToNode(new[]{new{QueueIndex=0,ConstructionId=18,DefinitionName=science.Item,
                TargetRow=8,TargetColumn=7,TargetTileIndex=615}});})};
        check(VisiblePurchase(placed,full,empty),"44.blank-to-district");
        check(!VisiblePurchase(placed,full) && !VisiblePurchase(placed with{First=Make(new{TileIndex=603})},full,empty) &&
            !VisiblePurchase(placed with{Queued=false},full,empty),"44.absent-is-not-vacant");
        foreach(var key in new[]{"DistrictName","VisibleDistrictGuid","TileIndex","TerritoryIndex","Column","Row","VisibilityState"})
            check(!VisiblePurchase(placed,full,edit(empty,n=>n["Map"]!["ExploredHexTiles"]![0]!.AsObject().Remove(key))),"44.before-"+key);
        check(!VisiblePurchase(placed,full,edit(empty,n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged")) &&
            !VisiblePurchase(placed,full,edit(empty,n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibleDistrictGuid"]=33)) &&
            !VisiblePurchase(placed,full,edit(empty,n=>n["Map"]!["ExploredHexTiles"]![0]!["DistrictName"]="River")),"44.unproven-blank");
        check(!VisiblePurchase(placed,full,edit(empty,n=>n["Meta"]!["SeatObservationSequence"]=8)) &&
            !VisiblePurchase(placed,edit(full,n=>n["Map"]!["ExploredTerritories"]![0]!["OwnerEmpireIndex"]=1),empty) &&
            !VisiblePurchase(placed,edit(full,n=>n["Meta"]!["LoadId"]="c"),empty),"44.scope");
        var newCell=placed.Last.List("Districts").Single();
        var identity=PlacementSuffix(placed,newCell,76,48,null);
        check(identity==" | Purchased constructionId=17 districtId=4844 | Next constructionId=18 at (7,8)" &&
            PlacementSuffix(placed with{Construction="18"},newCell,76,48,null)==null,"44.same-name-next");
        string treasury=$"Treasury {Number(placed.Before)} -> {Number(placed.After)} Money. Other changes may be included.";
        const string f="SUCCESS\nOwn cityId=949 F178 -> F181 | ";
        string receipt=f+"District (6,8) now "+science.Item+identity+" | "+treasury;
        check(BuyoutDetail(receipt,placed,178,181,identity)==true && !OnlyTreasury(receipt,placed,178,181) &&
            OnlyTreasury(f+treasury,placed,178,181) && !OnlyTreasury(f+treasury+"\n"+treasury,placed,178,181) &&
            BuyoutDetail(f+treasury,placed,178,181,identity)==false,"44.treasury-is-not-location");
        foreach(string bad in new[]{"(6,8)","4844","17 district","18 at","(7,8)","F181"})
            check(BuyoutDetail(receipt.Replace(bad,"?"),placed,178,181,identity)==false,"44.tampered-"+bad);
        check(BuyoutDetail(receipt+"\nNext constructionId=19",placed,178,181,identity)==false,"44.double-claim");
        J Stamped(J v,int time)=>edit(v,n=>{
            n["Meta"]!["WorldSeed"]=null;
            n["Meta"]!["CapturedAtUtc"]="2026-12-26T18:10:0"+time+"Z";
        });
        var pre=Stamped(empty,0);var post=Stamped(full,1);
        var converted=placed with{First=edit(science.First,n=>{
                n["TileIndex"]=603;var d=n["Districts"]![0]!;
                d["DistrictType"]="Exploitation";d["InactiveFlags"]="None";d["ExtractResource"]=null;
            }),Last=edit(placed.Last,n=>{
                n["TileIndex"]=603;var d=n["Districts"]![0]!;
                d["DistrictType"]="Extension";d["InactiveFlags"]="None";d["ExtractResource"]=true;
            })};
        check(ConvertedPurchase(converted,pre,post) && !ConvertedPurchase(placed,pre,post) &&
            !Vacant(converted) && Vacant(placed),"83.keep-id-versus-vacant");
        check(BuyoutDetail(receipt,converted,178,181,identity)==true && BuyoutDetail(receipt,converted,178,181)==false &&
            BuyoutDetail(receipt.Replace(identity!,""),converted,178,181)==true &&
            BuyoutDetail(receipt.Replace(identity!,""),converted,178,181,identity)==false,"83.no-historical-id-credit");
        foreach(var k in new[]{"InactiveFlags","DistrictType","Column","Row","DefinitionName","DistrictGuid","TileIndex","ExtractResource"})
            check(!ConvertedPurchase(converted with{First=edit(converted.First,n=>n["Districts"]![0]!.AsObject().Remove(k))},pre,post),
                "83.first-"+k);
        foreach(var k in new[]{"InactiveFlags","DistrictType","DistrictGuid","TileIndex","DefinitionName"})
            check(!ConvertedPurchase(converted with{Last=edit(converted.Last,n=>n["Districts"]![0]!.AsObject().Remove(k))},pre,post),
                "83.last-"+k);
        foreach(var k in new[]{"WorldSeed","CapturedAtUtc","EmpireIndex","GameId","LoadId","SeatObservationSequence","WorldWidth"})
            check(!ConvertedPurchase(converted,edit(pre,n=>n["Meta"]!.AsObject().Remove(k)),post) &&
                !ConvertedPurchase(converted,pre,edit(post,n=>n["Meta"]!.AsObject().Remove(k))),"83.scope-"+k);
        check(!ConvertedPurchase(converted,pre,Stamped(full,0)) &&
            !ConvertedPurchase(converted,pre,edit(post,n=>n["Meta"]!["WorldSeed"]=3)) &&
            !ConvertedPurchase(converted,edit(pre,n=>n["Map"]!["ExploredTerritories"]![0]!["OwnerEmpireIndex"]=2),post),"83.clock-and-owner");
        check(!ConvertedPurchase(converted with{First=edit(converted.First,n=>n["Districts"]![0]!["DistrictGuid"]=4)},pre,post) &&
            !ConvertedPurchase(converted with{First=edit(converted.First,n=>n["Districts"]![0]!["ExtractResource"]=true)},pre,post) &&
            !ConvertedPurchase(converted with{First=edit(converted.First,n=>n["Districts"]!.AsArray().Add(n["Districts"]![0]!.DeepClone()))},pre,post),
            "83.duplicate-or-replaced");
        foreach(string key in new[]{"constructionId=17","districtId=4844","constructionId=18","(7,8)","(6,8)"})
            check(BuyoutDetail(receipt.Replace(key,"bogus"),converted,178,181,identity)==false &&
                BuyoutDetail(receipt.Replace(key,"bogus"),converted,178,181)==false,"83.no-legacy-fallback-"+key);
    }
}
