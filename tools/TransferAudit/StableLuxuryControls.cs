using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Synthetic records only. Rehash the views and native rows after each mutation.
    // Exercise the real DirectResult hook, not just the menu comparison.
    static void StableLuxuryControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        const string kind="buyout_available_construction",op="OrderBuyoutAvailableConstruction";
        const string item="Extension_Base_Strategic04",ledger="Strategic04",raw="Resource04";
        const string basic="Extension_Base_Luxury",evidence="NewStrategicExtractorWithStableLuxuryDistricts";
        J Data(object value)=>JsonSerializer.SerializeToElement(value);
        string Utc(int sec)=>DateTimeOffset.UnixEpoch.AddSeconds(sec).ToString("O");
        J Site(bool built)=>Data(new{Column=2,Row=1,TileIndex=10,TerritoryIndex=5,DepositIndex=31,
            IsStrategic=true,NormalizedResourceId=ledger,ResourceName=raw,ExtractorDefinitionName=item,
            AlreadyExtracted=built,ExtractionUnlocked=true,IsAvailable=!built,IsPlacementValid=!built,
            CatalogMatchCount=1,SimulationCatalogMatchCount=1,IsInSettlementCatalog=true,FailureFlags="None",
            FullFailureFlags="None",PlacementFailureFlags="None",CanBuyWithMoney=true,CanAffordMoney=true,
            MoneyInstantCost=0,MoneyBuyoutCost=210,MoneyTotalCost=210,MoneyTotalExact=210,InfluenceTotalExact=0});
        const string any="Extension_ArtificialWonder_Test",specific="Extension_Wondrous_Resource23";
        J View(bool done,bool wonder){
            string luxury=wonder?any:specific;int q=done?4:2;
            return Data(new{
                Meta=new{BridgeVersion="0.6.20",EmpireIndex=1,EmpireGuid=180,IsAlive=true,GameId="g",LoadId="l",
                    Turn=4,SandboxFrame=done?23:20,SeatObservationSequence=done?8:7,CapturedAtUtc=Utc(done?40:30),
                    WorldWidth=8,WorldHeight=4},UnavailableSections=Array.Empty<string>(),
                Economy=new{FixedPointScale=1000,MoneyStockRaw=done?390000:600000,MoneyStockExact=done?390:600,
                    InfluenceStockRaw=4000,InfluenceStockExact=4,Resources=new object[]{
                        new{Name=ledger,MapResourceName=raw,IsDiscovered=true,IsStrategic=true,IsExtractionUnlocked=true,
                            ProducedAccessCount=q,TotalAccessCountExact=q,TotalAccessCount=q},
                        new{Name="Luxury23",MapResourceName="Resource23",IsStrategic=false,ProducedAccessCount=1,
                            TotalAccessCountExact=1,TotalAccessCount=1}}},
                Settlements=new[]{new{SettlementGuid=300,Status="City",Column=1,Row=1,TileIndex=9,
                    MainTerritoryIndex=5,AttachedTerritoryIndices=new[]{5,6},DepositDevelopmentOptions=new object[]{
                        Site(done),new{Column=3,Row=1,TileIndex=11,DepositIndex=32,TerritoryIndex=6,
                            IsStrategic=false,AlreadyExtracted=true,ExtractorDefinitionName=basic,
                            ResourceName="Resource23",NormalizedResourceId="Luxury23"},
                        new{Column=4,Row=1,TileIndex=12,DepositIndex=33,TerritoryIndex=5,IsStrategic=true,
                            AlreadyExtracted=true,ExtractorDefinitionName=item,ResourceName=raw,NormalizedResourceId=ledger}},
                    Districts=new object[]{
                        new{DistrictGuid=51,Column=2,Row=1,TileIndex=10,InactiveFlags="None",DefinitionName=done?item:"Exploitation",
                            ExtractResource=done?(bool?)true:null,DistrictType=done?"Extension":"Exploitation"},
                        new{DistrictGuid=52,Column=3,Row=1,TileIndex=11,InactiveFlags="None",DefinitionName=luxury,
                            DistrictType="Extension",IsWondrous=true,ExtractResource=true,
                            ExtractorPoiConstraint=wonder?"AnyLuxuryDeposit":"Authorized",ExtractorResourceName=wonder?"Any":"Luxury23"},
                        new{DistrictGuid=53,Column=4,Row=1,TileIndex=12,InactiveFlags="None",DefinitionName=item,ExtractResource=true}}}},
                Map=new{HexTilesIncluded=true,ExploredTerritories=new[]{5,6}.Select(i=>new{TerritoryIndex=i,
                    OwnerEmpireIndex=1,SettlementGuid=300,SettlementCenterTileIndex=9}).ToArray(),
                    ExploredHexTiles=new object[]{
                        new{TileIndex=10,Column=2,Row=1,TerritoryIndex=5,VisibilityState="LiveVisible",
                            ResourceDepositName=raw,ResourceDepositIndex=31,DistrictName=done?item:"",VisibleDistrictGuid=done?(int?)51:null},
                        new{TileIndex=11,Column=3,Row=1,TerritoryIndex=6,VisibilityState="LiveVisible",
                            ResourceDepositName="Resource23",ResourceDepositIndex=32,DistrictName=luxury,VisibleDistrictGuid=52}}}
            });
        }
        J Frame(bool done,bool wonder){
            var entries=new[]{new{Id=52,Column=3,Row=1,Territory=6,Definition=wonder?any:specific,Ledger="Luxury23",
                Resource="Resource23",Inactive="None",LocalProduced=1000,DepositAmount=1000,Produced=1000,Access=1000}};
            var strategic=entries[0] with{Id=53,Column=4,Territory=5,Definition=item,Ledger=ledger,Resource=raw,
                LocalProduced=2000,DepositAmount=2000,Produced=done?4000:2000,Access=done?4000:2000};
            var list=entries.Append(strategic).ToList();
            if(done)list.Add(strategic with{Id=51,Column=2});
            var sim=new{Seat=1,Frame=done?24:21,EconomicReadback=1,ExtractorReadback=1,RegionReadback=1,
                UnlistedExtractorReadback=1,SuspendedIdentityReadback=1,Balances=new{Money=done?390000:600000,Influence=4000},
                Settlements=new[]{new{Id=300,Status="City",Column=1,Row=1,Land=new{ReverseLinks=true,Territories=new[]{6,5}},
                    Extractors=list,UnlistedExtractors=Array.Empty<object>()}}};
            return Data(new{Game="g",Load="l",Revision=0,Turn=4,Frame=done?23:20,Tiles=32,One=1000,
                BeganUtc=Utc(done?35:25),Utc=Utc(done?37:28),DetailSchema=3,EconomicReadback=1,ExtractorReadback=1,
                UnlistedExtractorReadback=1,SuspendedIdentityReadback=1,Seats=new[]{new{Seat=1,IsAlive=true,
                    ExploredMask="/////w==",VisibleMask="/////w==",Simulation=sim}}});
        }

        var empty=Array.Empty<string>();
        var parameters=Data(new{settlementGuid="300",currency="Money",tileIndex="10",constructibleName=item,
            review=DepositReview(Site(false),1,4,"300","Money")});
        var args=Data(new{cityId="300",op="buyout",currency="Money",x=2,y=1,item});
        var row=Data(new{Turn=4,EmpireIndex=1,SubPhaseIndex=1,Round=3,ActionId="x",ToolCallId="x",ReceiptId="r",
            ActionType=kind,OrderType=op,Outcome="Applied",Succeeded=true,IsTimeout=false,OrderResponse="Valid",
            PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode="",EngineFailureFlags=empty,Parameters=parameters,
            ObservedBuyout=new{ActionId="x",GameId="g",LoadId="l",ViewerEmpireIndex=1,Turn=4,SettlementGuid=300,
                ConstructionId=202,DefinitionName=item,TileIndex=10,OrderType=op,OrderCurrencyType="Money",HasBeenBuyWith="Money",
                MoneyPaidExact=210,InfluencePaidExact=0,HasBeenBoughtOut=true,Completed=true,FailureFlags="None"}});
        var tool=Data(new{Turn=4,EmpireIndex=1,Round=3,ToolCallId="x",ReceiptId="r",ProviderCallSequence=9,
            ToolName="develop_deposit",Succeeded=true,VerifiedActions=1,OrderRows=1,PendingVerification=false,
            ArgumentsJson=args.GetRawText(),Delivery=new{Schema=1,InputFrame=20,InputObservation=7,InputCapturedAtUtc=Utc(30),
                ReturnedFrame=23,ReturnedObservation=8,ReturnedCapturedAtUtc=Utc(40)},
            Observation=new{GameId="g",LoadId="l",Turn=4,EmpireIndex=1,ActionIds=new[]{"x"},InputFrame=20,ReturnedFrame=23,
                Input=new{UnavailableSections=empty},Returned=new{UnavailableSections=empty}}});
        void Case(string label,Action<JsonNode>? change=null,bool positive=false,bool firstWonder=false,
            bool differentWonder=false,bool ordinary=false,bool noPair=false,bool late=false)
        {
            bool secondWonder=firstWonder!=differentWonder;
            var sample=Data(new{old=View(false,firstWonder),now=View(true,secondWonder),
                left=Frame(false,firstWonder),right=Frame(true,secondWonder),tool,row});
            if(change!=null)sample=edit(sample,change);
            var before=sample.P("old");var after=sample.P("now");var order=sample.P("row");var call=sample.P("tool");
            J Index(bool done,J view)=>Data(new{Turn=4,Seat=1,ActionId="x",ActionType=kind,ToolName="develop_deposit",
                Stage=done?"post_settle":"pre_action",SandboxFrame=done?23:20,Seq=done?61:60,Sha256=Digest(view.GetRawText())});
            var pre=Index(false,before);var post=Index(true,after);
            var trial=new Trial(new TransitControl([order],[call]));
            void Bind(bool done,J snapshot,J index){
                var sim=snapshot.List("Seats").Single().P("Simulation");
                if(done && late)return; // The direct ledger never registers a later revision.
                trial.directByView.Add(index.S("Sha256"),new(4,1,done?23:20,8,4,1000,sim,Digest(sim.GetRawText()),snapshot));
            }
            Bind(false,sample.P("left"),pre);Bind(true,sample.P("right"),post);
            var w=new ActionWitness(4,1,1,3,23,kind,op,order.P("Parameters"),args,before,after,"","LastBatch"){Primary=order};
            trial.CheckValue("OrderReceipt",4,1,3,-1,kind,"1","1");
            trial.CheckValue("ActionFrames",4,1,3,23,kind,"pair","pair");
            trial.CheckValue("ExecutionPair",4,1,3,23,kind,"1",noPair?"0":"1");
            trial.CheckValue("OrderReceipt",4,1,3,23,kind+".Execution","1","1");
            trial.CheckExtractor(w);
            var checks=trial.checks.ToArray();
            var original=trial.DirectResultCore(w,pre,post,checks);
            var current=trial.DirectResult(w,pre,post,checks,order,call);
            bool expected=positive?original is {State:"Mismatch",Evidence:"IndependentDistrictOrAccess"} &&
                current.State=="Match" && current.Evidence==evidence && current.Pre==original.Pre && current.Post==original.Post &&
                current.NativeBefore==original.NativeBefore && current.NativeAfter==original.NativeAfter:
                current.State==original.State && current.Evidence==original.Evidence &&
                    (ordinary?current is {State:"Match",Evidence:"NewExtractorAndResourceLedger"}:current.State!="Match");
            check(expected && trial.checks.SequenceEqual(checks),"stable-luxury."+label);
            if(!positive)return;
            check(checks.Any(r=>r.Stage=="FeedbackFacts" && r.Status=="LastBatch"),"stable-luxury.unreceived."+label);
            trial.CompareFacilities(before,sample.P("left").List("Seats").Single().P("Simulation"),4,1,20,1000,true,true);
            trial.CompareFacilities(after,sample.P("right").List("Seats").Single().P("Simulation"),4,1,23,1000,false,true);
            check(trial.checks.Count(r=>r.Status=="DistinctMenuAndDistrict" && r.Expected==basic &&
                r.Seen==(firstWonder?any:specific) && r.Key=="300.11.MenuAndBuilt")==2,"stable-luxury.split."+label);
        }

        JsonNode City(JsonNode n,string side="now")=>n[side]!["Settlements"]![0]!;
        JsonNode Menu(JsonNode n,int i,string side="now")=>City(n,side)["DepositDevelopmentOptions"]![i]!;
        JsonNode Hex(JsonNode n,int i,string side="now")=>n[side]!["Map"]!["ExploredHexTiles"]![i]!;
        JsonNode Seat(JsonNode n,string side="right")=>n[side]!["Seats"]![0]!;
        JsonNode Town(JsonNode n,string side="right")=>Seat(n,side)["Simulation"]!["Settlements"]![0]!;
        JsonNode Native(JsonNode n,int i,string side="right")=>Town(n,side)["Extractors"]![i]!;
        Case("authorized",positive:true);
        Case("any",positive:true,firstWonder:true);
        Case("no-exception",n=>{
            foreach(var side in new[]{"old","now"})Menu(n,1,side)["ExtractorDefinitionName"]=specific;
        },ordinary:true);
        Case("both-legitimate-but-different",differentWonder:true);
        Case("another-deposit",n=>{Menu(n,1)["DepositIndex"]=80;Hex(n,1)["ResourceDepositIndex"]=80;});
        Case("district-replaced",n=>{
            Native(n,0)["Id"]=90;City(n)["Districts"]![1]!["DistrictGuid"]=90;Hex(n,1)["VisibleDistrictGuid"]=90;
        });
        Case("only-post-differs",n=>Menu(n,1,"old")["ExtractorDefinitionName"]=specific);
        Case("local-changed",n=>Native(n,0)["LocalProduced"]=999);
        Case("same-deposit-twice",n=>Menu(n,2)["DepositIndex"]=32);
        Case("same-coordinate-twice",n=>n["now"]!["Map"]!["ExploredHexTiles"]!.AsArray().Add(Hex(n,1).DeepClone()));
        Case("same-guid-twice",n=>City(n)["Districts"]![2]!["DistrictGuid"]=52);
        Case("wrong-luxury-category",n=>City(n)["Districts"]![1]!["ExtractorPoiConstraint"]="AnyLuxuryDeposit");
        Case("wrong-resource",n=>Hex(n,1)["ResourceDepositName"]="Resource22");
        Case("wrong-menu",n=>Menu(n,1)["ExtractorDefinitionName"]=item);
        Case("wrong-target-menu",n=>Menu(n,0)["ExtractorDefinitionName"]=basic);
        Case("wrong-target-ID",n=>City(n,"old")["Districts"]![0]!["DistrictGuid"]=60);
        Case("unexplored-target",n=>Hex(n,0,"old")["VisibilityState"]="ExploredFogged");
        Case("fogged-veteran",n=>Hex(n,1)["VisibilityState"]="ExploredFogged");
        foreach(var side in new[]{"left","right"})foreach(var field in new[]{"VisibleMask","ExploredMask"})
            foreach(int tile in new[]{9,10,11})Case(side+"-"+field+"-"+tile,n=>{
                byte[] bits=[255,255,255,255];bits[tile>>3]&=(byte)(255^(1<<(tile&7)));
                Seat(n,side)[field]=Convert.ToBase64String(bits);
            });
        Case("unlisted",n=>Town(n)["UnlistedExtractors"]!.AsArray().Add(Native(n,0).DeepClone()));
        Case("suspended",n=>Town(n)["SuspendedExtractorIdentity"]=true);
        Case("reverse-links",n=>Town(n)["Land"]!["ReverseLinks"]=false);
        Case("different-claim",n=>Town(n)["Land"]!["Territories"]![0]=8);
        Case("wrong-pre-source",n=>Native(n,1,"left")["LocalProduced"]=2001);
        Case("wrong-post-source",n=>Native(n,2)["LocalProduced"]=1999);
        Case("wrong-delta",n=>Native(n,2)["Produced"]=2000);
        Case("wrong-deposit-amount",n=>Native(n,2)["DepositAmount"]=2001);
        Case("pre-account",n=>Seat(n,"left")["Simulation"]!["Balances"]!["Money"]=600001);
        Case("payment",n=>n["row"]!["ObservedBuyout"]!["MoneyPaidExact"]=209);
        Case("review",n=>n["row"]!["Parameters"]!["review"]="other");
        Case("same-seat-different-empire",n=>n["now"]!["Meta"]!["EmpireGuid"]=181);
        Case("other-load",n=>n["right"]!["Load"]="elsewhere");
        Case("wrong-clock",n=>n["tool"]!["Delivery"]!["ReturnedObservation"]=9);
        Case("post-overlaps-player",n=>n["right"]!["BeganUtc"]=Utc(30));
        Case("post-late",n=>n["right"]!["Utc"]=Utc(41));
        Case("false-simulation-frame",n=>Seat(n)["Simulation"]!["Frame"]=23);
        Case("unbound",noPair:true);
        Case("late-only",late:true);
        Case("other-tool",n=>n["tool"]!["ToolName"]="city_buyout");
        Case("two-receipts",n=>n["tool"]!["OrderRows"]=2);
        Case("wrong-order",n=>n["tool"]!["Observation"]!["ActionIds"]![0]="another");
    }
}
