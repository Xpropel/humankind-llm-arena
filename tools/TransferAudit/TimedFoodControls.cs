using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Synthetic reports. No archive or provider access and no generated checks for
    // execution, passage or score. ExactReceiver is a simulated input to this layer.
    sealed record FoodExercise(ActionWitness W,J Row,J Tool,SimulationWitness First,SimulationWitness Last);
    static FoodExercise TimedFoodExample(bool detail)
    {
        object? nil=null;
        const string kind="buyout_construction",order="OrderBuyoutConstructionAt",item="Repeatable_Food";
        string When(int second)=>DateTimeOffset.UnixEpoch.AddSeconds(second).ToString("O");
        object CityRow(bool food,int index)=>new{DefinitionName=food?item:"Building_A",ConstructionId=food?12:10,
            QueueIndex=index,Category=food?"Repeatable":"SettlementImprovement",TargetTileIndex=-1,TargetRow=-1,TargetColumn=-1,
            FailureFlags="None",BuyoutMoneyCost=food?20:3,BuyoutMoneyExact=food?20:3,InvestedProductionExact=1,ProductionCostExact=30,
            Presentation=new{Frozen=false,MoneyAffordable=true,MoneyAllowed=true,PopulationAllowed=false,InfluenceAllowed=false,FailureFlags="None"}};
        J Player(bool last){
            var meta=new{EmpireIndex=0,EmpireGuid=1,Turn=12,GameId="example",LoadId="A",IsAlive=true,WorldSeed=nil,
                WorldWidth=10,WorldHeight=5,BridgeVersion="0.6.20",SandboxFrame=last?7:4,SeatObservationSequence=last?8:7,
                CapturedAtUtc=When(last?6:3)};
            var econ=new{FixedPointScale=1000,MoneyStockRaw=last?80000:100000,MoneyStockExact=last?80:100,
                InfluenceStockRaw=5000,InfluenceStockExact=5};
            var status=new{DefinitionName="Status_City_RepeatableFood",CategoryName="StatusCategory_City_RepeatableFood",
                State=last?"Running":"TimedOut",TurnWhenApplied=last?12:9,RemainingTurns=last?2:0,InitialDuration=2};
            var queue=last?new[]{CityRow(false,0)}:new[]{CityRow(true,0),CityRow(false,1)};
            var city=new{SettlementGuid=17,OwnerEmpireIndex=0,Name="Testtown",Status="City",IsAbleToProduce=true,
                Column=1,Row=1,TileIndex=11,Population=4,ObservedConstructionQueueLength=queue.Length,ConstructionQueue=queue,
                ActiveStatuses=new[]{status},LiveMeasures=new{ExactYields=new{FoodProduced=last?14:10,Population=4,Industry=9,StabilityTarget=91},
                    Growth=new{Net=last?-1:-5,Stock=4}},
                UiInputs=new{AssignedPopulation=4},Workplaces=new[]{"Food","Industry","Money","Science"}
                    .Select(x=>new{WorkplaceType=x,AssignedPopulation=1,MaxSlots=2}).ToArray()};
            return FlagJson(new{Meta=meta,Economy=econ,Settlements=new[]{city},UnavailableSections=Array.Empty<string>()});
        }
        SimulationWitness Sample(bool last){
            int frame=last?7:4;
            object Entry(bool first)=>new{Id=first?12:10,Definition=first?item:"Building_A",Shared=false,Placed=false,
                Column=-1,Row=-1,Cost=30000,Invested=1000};
            var items=last?new[]{Entry(false)}:new[]{Entry(true),Entry(false)};
            var town=new{Id=17,Updated=frame,Column=1,Row=1,Status="City",Construction=new{Items=items,Count=items.Length},
                Output=new{Population=4000,FoodProduced=last?14000:10000,Growth=last?-1000:-5000,Stock=4000}};
            J sim=FlagJson(new{Frame=frame+1,Seat=0,EconomicReadback=1,Settlements=new[]{town},
                Balances=new{Money=last?80000:100000,Influence=5000}});
            J snap=FlagJson(new{Frame=frame,Turn=12,DetailSchema=3,Revision=1,One=1000,Tiles=50,Game="example",
                Load="A",BeganUtc=When(last?4:1),Utc=When(last?5:2),EconomicReadback=1,Seats=new[]{new{Seat=0,Simulation=sim}}});
            return new(12,0,frame,10,5,1000,sim,Digest(sim.GetRawText()),snap);
        }
        J args=FlagJson(new{cityId="17",index=0,mode="money"});
        J cmd=FlagJson(new{settlementGuid="17",constructionIndex="0",constructionId="12",currency="Money"});
        var tag=new{GameId="example",LoadId="A",Turn=12,ViewerEmpireIndex=0,OrderType=order,ActionId="food",
            SettlementGuid=17,ConstructionId=12,DefinitionName=item,HasBeenBuyWith="Money",OrderCurrencyType="Money",
            Completed=true,HasBeenBoughtOut=true,FailureFlags="None",MoneyPaidExact=20,Project=nil,TileIndex=nil,
            InfluencePaidExact=nil,PopulationInvested=nil,CompletionMoneyPaidExact=nil,CompletionPopulationInvestedExact=nil};
        const string lead="Native completion confirmed for Repeatable_Food in settlement 17 using Money. Native payment 20 Money. "+
            "Later cityId=17 F7 | Jobs assigned/slots Food 1/2, Industry 1/2, Money 1/2, Science 1/2 | "+
            "Head [0] Building_A Flags=None Frozen=False MoneyPrice=3 MoneyAffordable=True Treasury=80.0."+
            "\nOwn cityId=17 F4 -> F7 | Treasury 100 -> 80 Money. Other changes may be included.";
        const string statusLine="\nCity 17 F4 -> F7 | Bought [0] Repeatable_Food (constructionId=12) | Current [0] constructionId=10 | "+
            "Food output 10 -> 14 | Net growth -5 -> -1/t | Growth stock 4 -> 4. At F7 Status_City_RepeatableFood is running "+
            "(applied T12, 2 of 2 turns left). Other events may affect these readings.";
        string note=lead+(detail?statusLine:"");
        string body="SUCCESS: "+note+"\n- **Updated this turn** Money=80"+
            "\n- Buyout estimates F7, each from 80 Money | cityId=17 constructionId=10 cost 3, 77 left"+
            "\n  - *Affected City Shifts vs previous observation `[L2.4]`*: Testtown: FoodNet `-5.0->-1.0/t`";
        var primary=FlagJson(new{ActionId="food",ActionType=kind,OrderType=order,OrderResponse="Valid",PostOrderResponse="Valid",
            Succeeded=true,IsTimeout=false,PostOrderResponseValue=1,FailureCode=nil,EngineFailureFlags=nil,OutcomeKind=1,
            ObservedBuyout=tag,VerificationMessage=note});
        var w=new ActionWitness(12,0,1,5,7,kind,order,cmd,args,Player(false),Player(true),body,null){Primary=primary,ExactReceiver=14};
        var row=FlagEdit(primary,n=>{
            n["Turn"]=12;n["EmpireIndex"]=0;n["Round"]=5;n["SubPhaseIndex"]=1;n["Parameters"]=JsonNode.Parse(cmd.GetRawText());
            n["Outcome"]="Applied";n["ReceiptId"]="test";n["ToolCallId"]="food";});
        J tool=FlagJson(new{Turn=12,EmpireIndex=0,Round=5,ProviderCallSequence=11,ToolCallId="food",ReceiptId="test",
            ToolName="city_buyout",ArgumentsJson=args.GetRawText(),Succeeded=true,PendingVerification=false,VerifiedActions=1,OrderRows=1,
            Delivery=new{Schema=1,InputFrame=4,ReturnedFrame=7,InputObservation=7,ReturnedObservation=8,
                InputCapturedAtUtc=When(3),ReturnedCapturedAtUtc=When(6),BodyChars=body.Length,BodySha256=Digest(body)},
            Observation=new{Turn=12,EmpireIndex=0,GameId="example",LoadId="A",ActionIds=new[]{"food"},InputFrame=4,ReturnedFrame=7,
                Input=new{UnavailableSections=Array.Empty<string>()},Returned=new{UnavailableSections=Array.Empty<string>()}}});
        return new(w,row,tool,Sample(false),Sample(true));
    }

    static void TimedFoodControls(Action<bool,string> check)
    {
        void Verify(string name,bool ok)=>check(ok,"TimedFood."+name);
        var old=TimedFoodExample(false);var full=TimedFoodExample(true);
        void Case(FoodExercise x,string name,bool effect=true,bool native=true,bool sent=true,bool detailed=false)
        {
            var trial=new Trial(new TransitControl([x.Row],[x.Tool]));
            trial.CheckPurchase(x.W,x.Tool,x.Row,0,1);
            var rows=trial.checks.ToArray();
            bool Match(string stage,string key)=>rows.Where(t=>t.Stage==stage && t.Key.EndsWith("."+key,StringComparison.Ordinal))
                .ToArray() is [{Status:"Match"}];
            var target=PurchaseResult(x.W,x.First,x.Last,rows);
            Verify(name+".asset",Match("GameEffect","Asset")==effect);
            Verify(name+".native",(target.State=="Match")==native &&
                (!native || target.Evidence=="NativeMoneyQueueFoodOutputAndGrowth"));
            Verify(name+".delivered",Match("FeedbackFacts","FoodPaymentHeadBalanceAndGrowth")==sent);
            Verify(name+".status",Match("PurchaseDetail","StatusDurationAndGrossOutput")==detailed &&
                (!sent || detailed || rows.SingleOrDefault(t=>t.Stage=="PurchaseDetail")?.Status=="GrowthOnly"));
        }
        Case(old,"fiveLines");
        Case(full,"sixLines",detailed:true);
        Case(old with{W=old.W with{Before=FlagEdit(old.W.Before,n=>n["Settlements"]![0]!["ActiveStatuses"]=new JsonArray())}},"legacy");
        void No(FoodExercise x,string name)=>Case(x,name,false,false,false);
        // Mutate the identity alone. Do not alter the verified action, amounts or clocks.
        FoodExercise EmpireCase(FoodExercise sample,string left,string right,bool legacy=false)
        {
            J WithId(J v,string raw,bool prior)=>FlagEdit(v,n=>{
                if(raw=="")n["Meta"]!.AsObject().Remove("EmpireGuid");
                else n["Meta"]!["EmpireGuid"]=JsonNode.Parse(raw);
                if(legacy && prior)n["Settlements"]![0]!["ActiveStatuses"]=new JsonArray();
            });
            return sample with{W=sample.W with{Before=WithId(sample.W.Before,left,true),
                After=WithId(sample.W.After,right,false)}};
        }
        No(EmpireCase(old,"1","2"),"changedEmpire");
        No(EmpireCase(full,"1","2"),"changedEmpireDetail");
        No(EmpireCase(old,"","1"),"missingEmpire");
        foreach(string raw in new[]{"null","0","-1","1.5","1e2","\"1\"","18446744073709551616"})
            No(EmpireCase(old,raw,raw),"badEmpire."+raw);
        Case(EmpireCase(full,"18446744073709551615","18446744073709551615"),"largeEmpire",detailed:true);
        Case(EmpireCase(old,"","",legacy:true),"emptyPriorLegacy");
        void Change(string name,bool after,Action<JsonNode> mutation)
        {
            J Changed(J v)=>FlagEdit(v,n=>mutation(n["Settlements"]![0]!));
            var w=old.W;
            No(old with{W=after ? (w with{After=Changed(w.After)}) : (w with{Before=Changed(w.Before)})},name);
        }
        Change("missing",false,c=>c.AsObject().Remove("ActiveStatuses"));
        Change("null",false,c=>c["ActiveStatuses"]=null);
        Change("expiredTwice",false,c=>c["ActiveStatuses"]!.AsArray().Add(c["ActiveStatuses"]![0]!.DeepClone()));
        Change("runningTwice",true,c=>c["ActiveStatuses"]!.AsArray().Add(c["ActiveStatuses"]![0]!.DeepClone()));
        foreach(bool after in new[]{false,true}){
            void Alter(string name,Action<JsonNode> mut)=>Change(name+"."+after,after,c=>mut(c["ActiveStatuses"]![0]!));
            Alter("name",s=>s["DefinitionName"]="Other");
            Alter("category",s=>s["CategoryName"]="Other");
            Alter("state",s=>s["State"]=after?"TimedOut":"Running");
            Alter("turn",s=>s["TurnWhenApplied"]=after?11:10);
            Alter("duration",s=>s["InitialDuration"]=3);
            Alter("remaining",s=>s["RemainingTurns"]=1);
            Alter("unset",s=>s.AsObject().Remove("RemainingTurns"));
            Change("crossCity."+after,after,c=>c["SettlementGuid"]=18);
        }
        Change("later",false,c=>c["ActiveStatuses"]![0]!["TurnWhenApplied"]=int.MaxValue);
        Change("sameOutput",true,c=>c["LiveMeasures"]!["ExactYields"]!["FoodProduced"]=10);
        Change("sameNet",true,c=>c["LiveMeasures"]!["Growth"]!["Net"]=-5);
        Change("stock",true,c=>c["LiveMeasures"]!["Growth"]!["Stock"]=3);
        Change("population",true,c=>c["LiveMeasures"]!["ExactYields"]!["Population"]=5);
        Change("frozen",false,c=>c["ConstructionQueue"]![0]!["Presentation"]!["Frozen"]=true);
        Change("price",false,c=>c["ConstructionQueue"]![0]!["BuyoutMoneyExact"]=21);
        Change("otherHead",false,c=>c["ConstructionQueue"]![0]!["ConstructionId"]=13);
        J Duplicate(J v,int i)=>FlagEdit(v,c=>c["Settlements"]![0]!["ConstructionQueue"]![i]!["DefinitionName"]="Repeatable_Food");
        No(old with{W=old.W with{Before=Duplicate(old.W.Before,1),After=Duplicate(old.W.After,0)}},"duplicateFood");
        Change("switchedTail",true,c=>c["ConstructionQueue"]![0]!["Category"]="Unit");
        Change("foreignTail",true,c=>c["ConstructionQueue"]![0]!["ConstructionId"]=19);
        No(old with{W=old.W with{Primary=FlagEdit(old.W.Primary,j=>j["ObservedBuyout"]!["ConstructionId"]=10)}},"tag");
        No(old with{W=old.W with{Primary=FlagEdit(old.W.Primary,j=>j["ObservedBuyout"]!["MoneyPaidExact"]=19)}},"paid");
        No(old with{W=old.W with{Args=FlagEdit(old.W.Args,j=>j["index"]=1)}},"slot");
        No(old with{Row=FlagEdit(old.Row,j=>j["ActionId"]="other")},"action");
        No(old with{Tool=FlagEdit(old.Tool,j=>j["ReceiptId"]="other")},"receiptId");
        No(old with{Tool=FlagEdit(old.Tool,j=>j["OrderRows"]=2)},"twoOrders");
        No(old with{Tool=FlagEdit(old.Tool,j=>j["Delivery"]!["InputObservation"]=6)},"input");
        No(old with{Tool=FlagEdit(old.Tool,j=>j["Delivery"]!["ReturnedCapturedAtUtc"]=j["Delivery"]!["InputCapturedAtUtc"]!.DeepClone())},"clock");
        Case(old with{W=old.W with{ExactReceiver=0}},"missingReceiver",sent:false);
        Case(old with{W=old.W with{Delivery="LastBatch",Body=""}},"undelivered",sent:false);
        Case(old with{Tool=FlagEdit(old.Tool,j=>j["Delivery"]!["BodyChars"]=1)},"bodySize",sent:false);
        Case(old with{Tool=FlagEdit(old.Tool,j=>j["Delivery"]!["BodySha256"]=Digest("x"))},"bodyHash",sent:false);
        Case(old with{Row=FlagEdit(old.Row,j=>j["VerificationMessage"]="other")},"receiptText",sent:false);
        foreach(string token in new[]{"constructionId=12","F4 -> F7","Food output 10","Net growth -5","Growth stock 4",
            "applied T12","2 of 2 turns","cityId=17 constructionId=10","77 left","FoodNet "})
        {
            string Alter(string raw)=>raw.Replace(token,token+"X",StringComparison.Ordinal);
            string body=Alter(full.W.Body);
            Verify("present."+token,body!=full.W.Body);
            J Note(J row)=>FlagEdit(row,j=>j["VerificationMessage"]=Alter(row.S("VerificationMessage")));
            Case(full with{W=full.W with{Body=body,Primary=Note(full.W.Primary)},Row=Note(full.Row),
                Tool=FlagEdit(full.Tool,j=>{j["Delivery"]!["BodySha256"]=Digest(body);j["Delivery"]!["BodyChars"]=body.Length;})},
                "signed."+token,sent:false);
        }
        void Native(string name,Action<JsonNode> mutation)
        {
            J snap=FlagEdit(old.Last.Snapshot,j=>mutation(j["Seats"]![0]!["Simulation"]!));
            J sim=snap.P("Seats")[0].P("Simulation");
            Case(old with{Last=old.Last with{Actual=sim,NativeSha256=Digest(sim.GetRawText()),Snapshot=snap}},name,native:false);
        }
        foreach(string key in new[]{"FoodProduced","Growth","Stock","Population"})
            Native("output."+key,j=>j["Settlements"]![0]!["Output"]![key]=0);
        Native("unknown",j=>j["Settlements"]![0]!["Output"]!.AsObject().Remove("FoodProduced"));
        Native("wrongBalance",j=>j["Balances"]!["Money"]=80001);
        Native("wrongCity",j=>j["Settlements"]![0]!["Id"]=18);
        Native("wrongItem",j=>j["Settlements"]![0]!["Construction"]!["Items"]![0]!["Id"]=11);
        Native("wrongInvestment",j=>j["Settlements"]![0]!["Construction"]!["Items"]![0]!["Invested"]=1100);
        Native("sameFrame",j=>j["Frame"]=7);
        Case(old with{Last=old.Last with{Viewer=1}},"viewer",native:false);
        Case(old with{Last=old.Last with{NativeSha256=old.First.NativeSha256}},"simulationIdentity",native:false);
        Case(old with{Last=old.Last with{Snapshot=FlagEdit(old.Last.Snapshot,j=>j["Load"]="B")}},"otherLoad",native:false);
        Case(old with{Last=old.Last with{Snapshot=FlagEdit(old.Last.Snapshot,j=>
            j["BeganUtc"]=old.W.Before.At("Meta.CapturedAtUtc").Value())}},"overlap",native:false);
        Case(old with{Last=old.Last with{Snapshot=FlagEdit(old.Last.Snapshot,j=>
            j["Utc"]=DateTimeOffset.UnixEpoch.AddSeconds(7).ToString("O"))}},"late",native:false);
    }
}
