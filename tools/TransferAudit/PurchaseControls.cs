using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void PurchaseControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        DirectFoodControls(check);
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

    // Exercise the actual purchase router with a single catalog order. Neither
    // a complete reply nor a native sample for a queued item can turn this into
    // an independently verified asset or a receipt for a status or food gain.
    static void DirectFoodControls(Action<bool,string> check)
    {
        const string kind="buyout_available_construction",order="OrderBuyoutAvailableConstruction";
        const string item="Repeatable_Food",receipt="004433221100aabbccddeeff00112233";
        const string notice="Native completion confirmed for Repeatable_Food in settlement 17 using Money. "+
            "Native payment 20 Money, 0 Influence.";
        var seed=TimedFoodExample(false);
        J args=FlagJson(new{cityId="17",mode="money",available=true,item});
        J p=FlagJson(new{settlementGuid="17",currency="Money",constructibleName=item});
        J ticket=FlagEdit(seed.W.Primary,n=>{
            n["ActionType"]=kind;n["OrderType"]=order;n["VerificationMessage"]=notice;
            n["ObservedBuyout"]!["OrderType"]=order;
            n["ObservedBuyout"]!["InfluencePaidExact"]=0;
        });
        J Page(bool last)=>FlagEdit(last?seed.W.After:seed.W.Before,n=>{
            n["Meta"]!["NumberOfMajorEmpires"]=4;
            n["Economy"]!["MoneyStock"]=last?80:100;n["Economy"]!["InfluenceStock"]=5;
            var city=n["Settlements"]![0]!;
            city["AvailableConstructions"]=JsonSerializer.SerializeToNode(new[]{new{DefinitionName=item,
                Category="Repeatable",IsAvailable=true,FailureFlags="None",FullFailureFlags="None",
                IsSharedParticipation=false,IsEmpireWideConstruction=false,IsArtificialWonder=false,ProviderEmpireIndex=-1,
                IsPositionable=false,MoneyInstantExact=0,InfluenceInstantExact=0,PopulationInstantExact=0,
                BuyoutMoneyExact=last?81:20,OrderMoneyBuyoutExact=last?81:20,CanAffordMoneyBuyout=!last}});
            city["ConstructionQueue"]=JsonSerializer.SerializeToNode(new[]{
                new{QueueIndex=0,ConstructionId=21,DefinitionName="Building_B",Category="SettlementImprovement",
                    TargetTileIndex=-1,TargetRow=-1,TargetColumn=-1},
                new{QueueIndex=1,ConstructionId=22,DefinitionName="Extension_C",Category="ExtensionDistrict",
                    TargetTileIndex=15,TargetRow=1,TargetColumn=5}});
            city["ObservedConstructionQueueLength"]=2;
            var states=city["ActiveStatuses"]!.AsArray();
            if(!last)states.Clear();
            states.Add(JsonSerializer.SerializeToNode(new{DefinitionName="Status_Test",CategoryName="Test",
                State="Running",TurnWhenApplied=11,RemainingTurns=1,InitialDuration=2}));
        });
        var sample=seed.W with{Kind=kind,Order=order,Primary=ticket,Args=args,Parameters=p,
            Before=Page(false),After=Page(true),Body="SUCCESS: "+notice};
        J Tool(ActionWitness w)=>FlagEdit(seed.Tool,n=>{
            n["ReceiptId"]=receipt;n["IsEndTurnGate"]=false;n["ArgumentsJson"]=w.Args.GetRawText();
            n["Delivery"]!["BodyChars"]=w.Body.Length;n["Delivery"]!["BodySha256"]=Digest(w.Body);
        });
        J Row(ActionWitness w)=>FlagEdit(seed.Row,n=>{
            n["ReceiptId"]=receipt;n["Parameters"]=JsonNode.Parse(w.Parameters.GetRawText());
            n["ActionType"]=w.Kind;n["OrderType"]=w.Order;n["VerificationMessage"]=notice;
            n["ObservedBuyout"]=JsonNode.Parse(w.Primary.P("ObservedBuyout").GetRawText());
        });
        void Case(string name,ActionWitness w,bool yes=false,J? alternateTool=null,J? alternateRow=null)
        {
            var tool=alternateTool??Tool(w);var row=alternateRow??Row(w);
            string hash=ToolDigest(tool.S("ToolCallId"),tool.S("ToolName"),tool.S("ArgumentsJson"));
            var call=FlagJson(new{Turn=w.T,EmpireIndex=w.Seat,Round=w.Round,PhaseKind="Interactive",SubPhaseIndex=1,
                CallSequence=11,ReturnedToolDigests=new[]{name=="hash"?new string('D',64):hash}});
            J[] ledger=name=="duplicate-receipt"?[row,row]:[row];
            J[] batch=name=="other-tool"?[tool,FlagJson(new{ProviderCallSequence=11,ToolName="view_panel"})]:[tool];
            var tr=new Trial(new TransitControl(ledger,batch),[call]);
            if(name!="provider")tr.transitProviders.Add(11);
            tr.CheckValue("ActionFrames",w.T,w.Seat,w.Round,w.Frame,kind,"pair","pair");
            tr.CheckValue("OrderReceipt",w.T,w.Seat,w.Round,w.Frame,kind,"1","1");
            tr.CheckPurchase(w,tool,row,0,1);
            var checks=tr.checks.Where(line=>line.Stage=="GameEffect").ToArray();
            var native=PurchaseResult(w,seed.First,seed.Last,checks);
            tr.RecordOutcome(row,tool,0,0,w.Delivery,w.Body,native);
            var x=tr.outcomes.Single();
            bool exact=checks is [{Status:"Match"},{Status:"UnsupportedAsset"}] &&
                checks[0].Key==kind+".SelectedPaymentAndQueue" && checks[1].Key==kind+".Asset" &&
                x.State=="UnsupportedAsset" && x.Issues==0 && CashEvidence(w,w.Primary)==null;
            check((yes?exact:checks.All(line=>line.Status!="Match") && x.State!="Match") &&
                x.FeedbackChecks==0 && !tr.Specific(x) && !tr.AlignedReceipt(x) && !tr.DetailedNext(x) &&
                native.State!="Match" && !ConfirmedTarget(tr.directTargets.Single()) &&
                (!yes || native.Evidence=="NoBoundCashPurchase" && x.Returned==(w.Delivery??"Unverified")),
                "DirectFood."+name);
        }
        Case("new-price-unaffordable",sample,true);
        Case("no-receiver",sample with{Body="",Delivery="NoFollowingRequest",ExactReceiver=0},true);
        Case("no-borrowed-queue",sample with{Body=seed.W.Body},true);
        foreach(string key in new[]{"provider","hash","duplicate-receipt","other-tool"})Case(key,sample);
        Case("owner",sample,alternateTool:FlagEdit(Tool(sample),n=>n["Observation"]!["EmpireIndex"]=1));
        Case("utc",sample,alternateTool:FlagEdit(Tool(sample),n=>n["Delivery"]!["InputCapturedAtUtc"]=null));
        Case("action",sample,alternateTool:FlagEdit(Tool(sample),n=>n["Observation"]!["ActionIds"]![0]="other"));
        Case("order",sample,alternateRow:FlagEdit(Row(sample),n=>n["ObservedBuyout"]!["MoneyPaidExact"]=19));
        Case("pending",sample with{Primary=FlagEdit(ticket,n=>n["OutcomeKind"]=2)});
        Case("index",sample with{Args=FlagEdit(args,n=>n["index"]=0)});
        Case("queued",sample with{Args=FlagEdit(args,n=>n["available"]=false)});
        Case("site",sample with{Parameters=FlagEdit(p,n=>n["tileIndex"]="15")});
        Case("definition",sample with{Args=FlagEdit(args,n=>n["item"]="Repeatable_Science")});
        void Receipt(string name,Action<JsonNode> edit)=>Case(name,sample with{
            Primary=FlagEdit(ticket,n=>edit(n["ObservedBuyout"]!))});
        Receipt("paid",n=>n["MoneyPaidExact"]=19);
        Receipt("wrong-city",n=>n["SettlementGuid"]=18);
        Receipt("not-completed",n=>n["Completed"]=false);
        Receipt("not-bought",n=>n["HasBeenBoughtOut"]=false);
        Receipt("retained-id",n=>n["ConstructionId"]=21);
        Receipt("influence",n=>n["InfluencePaidExact"]=1);
        Receipt("no-influence",n=>n["InfluencePaidExact"]=null);
        Receipt("typed-null",n=>n.AsObject().Remove("TileIndex"));
        Receipt("string-money",n=>n["MoneyPaidExact"]="20");
        foreach(string field in new[]{"CompletionMoneyPaidExact","CompletionPopulationInvestedExact","PopulationInvested","Project"})
            Receipt(field,n=>n[field]=0);

        JsonNode Town(JsonNode root)=>root["Settlements"]![0]!;
        JsonNode Catalog(JsonNode root)=>Town(root)["AvailableConstructions"]![0]!;
        JsonNode State(JsonNode root)=>Town(root)["ActiveStatuses"]![0]!;
        JsonNode Head(JsonNode root)=>Town(root)["ConstructionQueue"]![0]!;
        void Prior(string name,Action<JsonNode> edit,bool positive=false)=>
            Case(name,sample with{Before=FlagEdit(sample.Before,edit)},positive);
        void Later(string name,Action<JsonNode> edit,bool positive=false)=>
            Case(name,sample with{After=FlagEdit(sample.After,edit)},positive);
        Prior("empty-first",n=>Town(n)["ActiveStatuses"]!.AsArray().Clear(),true);
        Later("other-status",n=>Town(n)["ActiveStatuses"]!.AsArray().RemoveAt(1),true);
        Later("affordable-new-quote",n=>{
            var a=Catalog(n);a["BuyoutMoneyExact"]=40;a["OrderMoneyBuyoutExact"]=40;a["CanAffordMoneyBuyout"]=true;
        },true);
        Prior("unobserved",n=>Town(n).AsObject().Remove("ActiveStatuses"));
        Prior("prior-food",n=>State(n)["DefinitionName"]="Status_City_RepeatableFood");
        Prior("prior-category",n=>State(n)["CategoryName"]="StatusCategory_City_RepeatableFood");
        Later("twice",n=>Town(n)["ActiveStatuses"]!.AsArray().Add(State(n).DeepClone()));
        Later("none",n=>Town(n)["ActiveStatuses"]!.AsArray().RemoveAt(0));
        Later("old-turn",n=>State(n)["TurnWhenApplied"]=11);
        Later("expired",n=>State(n)["State"]="TimedOut");
        Later("wrong-category",n=>State(n)["CategoryName"]="Other");
        Later("short",n=>State(n)["RemainingTurns"]=1);
        Prior("multiple",n=>Town(n)["AvailableConstructions"]!.AsArray().Add(Catalog(n).DeepClone()));
        Prior("shared",n=>Catalog(n)["IsSharedParticipation"]=true);
        Prior("typed-as-building",n=>Catalog(n)["Category"]="SettlementImprovement");
        Prior("pre-quote",n=>Catalog(n)["OrderMoneyBuyoutExact"]=21);
        Prior("second-charge",n=>Catalog(n)["MoneyInstantExact"]=1);
        Later("price-alias",n=>Catalog(n)["BuyoutMoneyExact"]=20);
        Later("affordability",n=>Catalog(n)["CanAffordMoneyBuyout"]=true);
        Later("empire",n=>n["Meta"]!["EmpireGuid"]=2);
        Later("load",n=>n["Meta"]!["LoadId"]="B");
        Later("short-queue",n=>Town(n)["ObservedConstructionQueueLength"]=1);
        Later("other-site",n=>Head(n)["TargetColumn"]=1);
        Later("different-id",n=>Head(n)["ConstructionId"]=99);
        Later("different-category",n=>Head(n)["Category"]="Unit");
        Later("changed-pop",n=>{Town(n)["Population"]=6;Town(n)["LiveMeasures"]!["ExactYields"]!["Population"]=6;});
        Later("debit",n=>{var e=n["Economy"]!;e["MoneyStockRaw"]=79000;e["MoneyStockExact"]=79;e["MoneyStock"]=79;});
        Later("wallet",n=>n["Economy"]!["MoneyStockRaw"]=79999);
        Later("influence-mirror",n=>n["Economy"]!["InfluenceStock"]=6);
        Later("other-influence",n=>{var e=n["Economy"]!;e["InfluenceStockRaw"]=6000;e["InfluenceStockExact"]=6;e["InfluenceStock"]=6;});
        J SameName(J v)=>FlagEdit(v,n=>{Head(n)["DefinitionName"]=item;Head(n)["Category"]="Repeatable";});
        Case("same-name-in-queue",sample with{Before=SameName(sample.Before),After=SameName(sample.After)});
        // Only synthetic request envelopes reach this branch. Deliberately
        // leave the next provider response unaudited, as it is at dispatch.
        void Prefix(string change,bool accepted=false)
        {
            string Utc(int ms)=>DateTimeOffset.UnixEpoch.AddMilliseconds(ms).ToString("O");
            const string clock="\n\n[T12 E0 turn response 6/32] 27 response(s) left including this one.";
            var w=sample with{ExactReceiver=change=="plain"?14:0};
            if(change=="delivery")w=w with{Delivery="UnboundBody"};
            J Read(string name,string key,string argument,int ms)=>FlagJson(new{
                Turn=w.T,EmpireIndex=w.Seat,Round=w.Round,ProviderCallSequence=11,ToolName=name,ToolCallId=key,
                ArgumentsJson=argument,Succeeded=true,PendingVerification=false,IsEndTurnGate=false,
                TimestampUtc=Utc(ms),OrderRows=0,VerifiedActions=0,
                Delivery=new{Schema=1,InputFrame=4,ReturnedFrame=4,InputObservation=7,ReturnedObservation=7,
                    InputCapturedAtUtc=Utc(3000),ReturnedCapturedAtUtc=Utc(3000),BodySha256=Digest("read "+key),BodyChars=5+key.Length}});
            J a=Read("view_panel","panel","{\"tab\":\"cities\"}",4300);
            J b=Read("inspect_definition","inspect","{\"definitionType\":\"era\",\"definitionName\":\"Test\"}",4500);
            J paid=FlagEdit(Tool(w),n=>n["TimestampUtc"]=Utc(7000)),orderRow=Row(w);
            a=FlagEdit(a,n=>{
                n["ReceiptId"]=null;n["Observation"]=null;
                switch(change){
                    case "wrong-turn":n["Turn"]=13;break;
                    case "wrong-round":n["Round"]=4;break;
                    case "wrong-seat":n["EmpireIndex"]=1;break;
                    case "wrong-phase":n["SubPhaseIndex"]=2;break;
                    case "pending-read":n["PendingVerification"]=true;break;
                    case "failed-read":n["Succeeded"]=false;break;
                    case "read-error":n["ErrorCode"]="Error";break;
                    case "read-order":n["OrderRows"]=1;break;
                    case "read-verified":n["VerifiedActions"]=1;break;
                    case "read-gate":n["IsEndTurnGate"]=true;break;
                    case "read-observation":n["Observation"]=new JsonObject();break;
                    case "read-receipt":n["ReceiptId"]="other";break;
                    case "missing-time":n["TimestampUtc"]=null;break;
                    case "too-early":n["TimestampUtc"]=Utc(3900);break;
                    case "out-of-order":n["TimestampUtc"]=Utc(4900);break;
                    case "other-kind":n["ToolName"]="save_notes";break;
                    case "another-buy":n["ToolName"]="city_buyout";break;
                    case "read-order-text":n["Delivery"]!["OrderText"]=new JsonObject();break;
                    case "duplicate-key":n["ToolCallId"]="inspect";break;
                    case "read-digest":n["Delivery"]!["BodySha256"]=Digest("other");break;
                    case "read-frame":n["Delivery"]!["ReturnedFrame"]=5;break;
                    case "read-clock":n["Delivery"]!["ReturnedCapturedAtUtc"]=Utc(2999);break;
                    case "read-before":n["Delivery"]!["InputObservation"]=6;break;
                    case "other-stamp":n["Delivery"]!["InputObservation"]=6;n["Delivery"]!["ReturnedObservation"]=6;break;
                }
            });
            J[] batch=change switch{
                "one-read"=>[b,paid],
                "three-reads"=>[a,b,Read("view_panel","other","{\"tab\":\"military\"}",4700),paid],
                "buy-first"=>[paid,a,b],
                _=>[a,b,paid]};
            var hashes=batch.Select(x=>ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson"))).ToArray();
            if(change=="hash-order")Array.Reverse(hashes);
            if(change=="missing-digest")hashes=hashes[1..];
            if(change=="extra-digest")hashes=[..hashes,hashes[0]];
            J Function(J x)=>FlagJson(new{id=x.S("ToolCallId"),type="function",
                function=new{name=x.S("ToolName"),arguments=x.S("ArgumentsJson")}});
            J Message(J x){
                string id=x.S("ToolCallId"),result=id=="food"?w.Body+(change=="plain"?"":clock):"read "+id;
                if(id=="panel" && change=="read-tail" || id=="food" && change=="purchase-tail")result+=" extra";
                if(id=="food" && change=="wrong-clock")result=result.Replace("response 6/","response 7/");
                return FlagJson(new{role="tool",tool_call_id=id,content=result});
            }
            var echoed=batch.Select(Function).ToArray();var replies=batch.Select(Message).ToArray();
            if(change=="echo-swap")(echoed[0],echoed[1])=(echoed[1],echoed[0]);
            if(change=="echo-arguments")echoed[0]=FlagEdit(echoed[0],n=>n["function"]!["arguments"]="{}");
            if(change=="reply-swap")(replies[0],replies[1])=(replies[1],replies[0]);
            if(change=="reply-missing")replies=replies[1..];
            if(change=="reply-duplicate")replies=[..replies,replies[0]];
            if(change=="reply-id")replies[0]=FlagEdit(replies[0],n=>n["tool_call_id"]="foreign");
            if(change=="reply-body")replies[1]=FlagEdit(replies[1],n=>n["content"]="lost");
            J[] msgs=[FlagJson(new{role="system"}),FlagJson(new{role="user"}),
                FlagJson(new{role="assistant",tool_calls=echoed}),..replies];
            var doc=FlagJson(new{messages=msgs});
            J Call(bool end)=>FlagJson(new{Turn=w.T,EmpireIndex=w.Seat,Round=end?6:5,SubPhase=1,SubPhaseIndex=1,
                PhaseKind="Interactive",CallIndexWithinTurn=end?6:5,CallSequence=end?14:11,
                RequestedModel="fixture",ServedModel="fixture",Succeeded=true,ParseSucceeded=true,WireMatches=true,
                HttpStatusCode=200,StreamRequested=false,SseChunkCount=0,FinishReason="tool_calls",
                TimestampUtc=Utc(end?9000:4000),TotalElapsedMs=100,PromptTokens=100,CompletionTokens=10,
                RequestSha256=Digest(end?doc.GetRawText():"first"),ReturnedToolDigests=end?new[]{Digest("other")}:hashes});
            var sender=Call(false);var recipient=FlagEdit(Call(true),n=>{
                if(change=="next-seat")n["EmpireIndex"]=2;
                if(change=="interrupted")n["Round"]=7;
                if(change=="wire")n["WireMatches"]=false;
                if(change=="digest")n["RequestSha256"]=Digest("stale");
                if(change=="overlap")n["TotalElapsedMs"]=2500;
            });
            J[] ledger=change=="extra-order"?[orderRow,FlagEdit(orderRow,n=>n["ReceiptId"]="other")]:[orderRow];
            J[] records=change=="reused"?[FlagEdit(a,n=>n["ProviderCallSequence"]=7),..batch]:batch;
            if(change=="foreign-seq")records=[FlagEdit(a,n=>n["ProviderCallSequence"]=8),b,paid];
            var tr=new Trial(new TransitControl(ledger,records),[sender,recipient],
                FlagJson(new{GameId="example",LastLoadId="A",RedactedConfig=new{PlayerRoundsPerTurn=32}}));
            tr.transitProviders.Add(11);
            tr.mixedChecks.Add(new(11,w.Seat,"Fixture",true,true,true,true,change!="unsigned"));
            foreach(string stage in new[]{"ChosenTool","ArgumentSchema","FeedbackInRequest","WholeFeedbackBody"})
                foreach(var x in batch){
                    int f=stage switch{"ArgumentSchema"=>4,"WholeFeedbackBody"=>x.P("Delivery").I("ReturnedFrame"),_=>-1};
                    bool fault=change==stage && x.S("ToolCallId")=="inspect";
                    tr.CheckValue(stage,w.T,w.Seat,w.Round,f,x.S("ToolName"),"1",fault?"0":"1");
                }
            int start=tr.checks.Count;
            tr.CheckValue("ActionFrames",w.T,w.Seat,w.Round,w.Frame,kind,"pair","pair");
            tr.CheckValue("OrderReceipt",w.T,w.Seat,w.Round,w.Frame,kind,"1","1");
            tr.CheckPurchaseEvidence(w,paid,orderRow,0,1,c=>c.I("CallSequence")==14?doc:default);
            var facts=tr.checks.Skip(start).Where(x=>x.Stage=="GameEffect").ToArray();
            var native=PurchaseResult(w,seed.First,seed.Last,facts);
            tr.RecordOutcome(orderRow,paid,0,start,w.Delivery,w.Body,native);
            var outcome=tr.outcomes.Single();
            check((accepted?facts is [{Status:"Match"},{Status:"UnsupportedAsset"}] && outcome.State=="UnsupportedAsset":
                    facts is [{Status:"Mismatch"}] && outcome.State=="Mismatch") &&
                facts[0].Key==kind+".SelectedPaymentAndQueue" && native.Evidence=="NoBoundCashPurchase" &&
                !ConfirmedTarget(tr.directTargets.Single()) && outcome.FeedbackChecks==0 &&
                !tr.Specific(outcome) && !tr.DetailedNext(outcome) && !tr.AlignedReceipt(outcome),"DirectFoodBatch."+change);
        }
        foreach(var mode in new[]{"two-reads","one-read","three-reads","plain"})Prefix(mode,true);
        foreach(var mode in new[]{"wrong-turn","wrong-round","wrong-seat","wrong-phase","pending-read","failed-read",
            "read-error","read-order","read-verified","read-gate","read-observation","read-receipt","missing-time",
            "too-early","out-of-order","other-kind","another-buy","read-order-text","duplicate-key","read-digest",
            "read-frame","read-clock","read-before","other-stamp","buy-first","hash-order","missing-digest","extra-digest",
            "echo-swap","echo-arguments","reply-swap","reply-missing","reply-duplicate","reply-id","reply-body","read-tail",
            "purchase-tail","wrong-clock","next-seat","interrupted","wire","digest","overlap","extra-order","reused",
            "foreign-seq","unsigned","delivery","ChosenTool","ArgumentSchema","FeedbackInRequest","WholeFeedbackBody"})Prefix(mode);

    }
}
