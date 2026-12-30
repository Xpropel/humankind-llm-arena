using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record DirectPeopleCase(ActionWitness W,J Order,J Tool,SimulationWitness First,SimulationWitness Last);
    // An off-queue completion and three unchanged queue rows. The first
    // queue entry has a placement. Its progress and the reserve are separate.
    static DirectPeopleCase DirectPeopleExample(bool extra=false)
    {
        const string kind="buyout_available_construction",item="Infrastructure_Industry_Family02_01",
            order="OrderBuyoutAvailableConstructionWithPopulation";
        string[] names=["Extension_Synthetic","Infrastructure_Food_Family04_02","Infrastructure_Industry_Family04_01"];
        int[] keys=[340,263,262];string[] jobs=["Food","Industry","Money","Science"];
        int[] slots=[4,4,3,6];int[] Counts(bool last)=>[4,4,0,last?4:5];
        string Clock(bool last,int offset=3)=>DateTimeOffset.UnixEpoch.AddMinutes(last?2:1).AddMilliseconds(offset).ToString("O");
        const int width=76,height=43,center=902;
        object? nil=null;
        J Player(bool last){
            int total=last?12:13;
            var catalog=new{Category="SettlementImprovement",DefinitionName=item,IsPositionable=false,ProviderEmpireIndex=-1,
                IsSharedParticipation=false,FailureFlags="None",FullFailureFlags="None",IsAvailable=true,CanBeBoughtOutWithPopulation=nil,
                PopulationInstantExact=0,PopulationInstantCost=0,CanAffordPopulationBuyout=true,CanAffordOrderPopulationBuyout=true,BuyoutPopulationExact=1};
            var ui=new{FailureFlags="None",Frozen=false,PopulationAllowed=true,PopulationButtonVisible=true,
                PopulationAffordable=true,MoneyAllowed=true,MoneyAffordable=false,InfluenceAllowed=false};
            var queue=names.Select((name,i)=>new{QueueIndex=i,DefinitionName=name,ConstructionId=keys[i],
                Category=i==0?"ExtensionDistrict":"SettlementImprovement",ProductionCostExact=i==0?181:100,
                InvestedProductionExact=i==0?30.3m:0m,TargetTileIndex=i==0?2148:-1,TargetColumn=i==0?20:-1,
                TargetRow=i==0?28:-1,Presentation=ui,BuyoutMoneyExact=63.45m,BuyoutPopulationExact=2}).ToArray();
            var prior=Enumerable.Range(0,5).Select(k=>"Infrastructure_Demo_"+k);
            var city=new{SettlementGuid=1204,TileIndex=center,Column=center%width,Row=center/width,Status="City",CityFlags="None",
                Population=total,QueuedPopulation=0,ObservedConstructionQueueLength=3,CurrentProductionStock=last?5.005m:0m,
                CurrentProductionInvested=30.3m,ConstructionQueue=queue,AvailableConstructions=last?Array.Empty<object>():new object[]{catalog},
                BuiltInfrastructuresObserved=true,BuiltInfrastructures=(last?prior.Append(item):prior).Select(n=>new{DefinitionName=n}),
                UiInputs=new{AssignedPopulation=total},PopulationAssignmentPolicyName="",WorkplacePriorityOrder=jobs,
                Workplaces=jobs.Select((j,i)=>new{WorkplaceType=j,AssignedPopulation=Counts(last)[i],MaxSlots=slots[i],AssignmentPriority=3-i}),
                LiveMeasures=new{QueuedPopulation=0,InvestedPopulation=0,UnemployedPopulation=0,Growth=new{Net=last?39.553m:33.457m},
                    ExactYields=new{Population=total,Industry=last?152.9m:145.2m,StabilityTarget=60}}};
            return FlagJson(new{
                Meta=new{GameId="synthetic",LoadId="one",Turn=30,EmpireIndex=1,EmpireGuid=41,WorldWidth=width,WorldHeight=height,
                    WorldWrap=true,BridgeVersion="0.6.20",SeatObservationSequence=last?199:198,CapturedAtUtc=Clock(last),
                    SandboxFrame=last?539:536,NumberOfMajorEmpires=4,IsAlive=true,WorldSeed=nil},
                UnavailableSections=Array.Empty<string>(),Settlements=new[]{city},
                Economy=new{FixedPointScale=1000,MoneyStockRaw=38535,MoneyStockExact=38.535m,InfluenceStockRaw=463736,InfluenceStockExact=463.736m},
                EraAndCulture=new{CurrentEraIndex=2,EraStarsEarned=4,EraStarsRequired=7,EraStars=new[]{
                    new{DefinitionName="Fame_EraStar_Farmer",LocalizedName="Farmer",Orientation="Farmer",UnlockedLevel=1,
                        MaxLevel=3,CurrentScoreExact=last?29:30,NextThresholdExact=45}}}
            });
        }
        SimulationWitness Witness(bool last){
            int total=last?12:13,frame=last?539:536;
            var queue=names.Select((n,i)=>new{Definition=n,Id=keys[i],Shared=false,Placed=i==0,Column=i==0?20:-1,Row=i==0?28:-1,
                Cost=i==0?181000:100000,Invested=i==0?30300:0}).ToArray();
            var town=new{Id=1204,Column=center%width,Row=center/width,Status="City",
                PopulationLedger=new{City=1204,Viewer=1,Population=total*1000,Queued=0,Invested=0},
                Output=new{Population=total*1000,Growth=last?39553:33457,Industry=last?152900:145200,StabilityTarget=60000},
                Priority=jobs,Assignment=new{Definition="",Stored=jobs,ByJob=jobs.Select((j,i)=>new{Job=j,Weight=3-i})},
                Jobs=new{Assigned=total,Idle=0,Food=4000,FoodSlots=4000,Industry=4000,IndustrySlots=4000,
                    Money=0,MoneySlots=3000,Science=last?4000:5000,ScienceSlots=6000},
                Construction=new{Count=queue.Length,Reserve=last?5005:0,Items=queue}};
            J sim=FlagJson(new{Seat=1,Frame=frame+1,EconomicReadback=1,PopulationReadback=1,AssignmentReadback=1,
                Settlements=new[]{town},Balances=new{Money=38535,Influence=463736}});
            J shot=FlagJson(new{DetailSchema=3,One=1000,Tiles=width*height,Game="synthetic",Load="one",Turn=30,Frame=frame,
                BeganUtc=Clock(last,1),Utc=Clock(last,2),Revision=last?1:0,EconomicReadback=1,AssignmentReadback=1,PopulationReadback=1,
                Seats=new[]{new{Seat=1,IsAlive=true,Simulation=sim}}});
            return new(30,1,frame,width,height,1000,sim,Digest(sim.GetRawText()),shot);
        }
        var args=FlagJson(new{cityId="1204",mode="pop",available=true,item});
        var cmd=FlagJson(new{settlementGuid="1204",currency="Population",constructibleName=item});
        var tag=new{ActionId="purchase",OrderType=order,ViewerEmpireIndex=1,Turn=30,GameId="synthetic",LoadId="one",
            SettlementGuid=1204,ConstructionId=375,DefinitionName=item,HasBeenBuyWith="Population",PopulationInvested=1,
            Completed=true,HasBeenBoughtOut=true,FailureFlags="None",TileIndex=nil,OrderCurrencyType=nil,Project=nil,
            MoneyPaidExact=nil,InfluencePaidExact=nil,CompletionMoneyPaidExact=nil,CompletionPopulationInvestedExact=nil};
        string header="Native completion confirmed for "+item+" in settlement 1204 using Population. "+
            "Native payment 1 Population. Later cityId=1204 F539 | Jobs assigned/slots Food 4/4, Industry 4/4, Money 0/3, Science 4/6 | "+
            "Head [0] Extension_Synthetic Flags=None Frozen=False MoneyPrice=63.45 MoneyAffordable=False Treasury=38.535 PopulationPrice=2 PopulationAffordable=True.";
        string detail="\nOwn cityId=1204 F536 -> F539 | Added infrastructure "+item+
            " | Direct purchase #375 | Queue order unchanged (3 items) | Production reserve 0 -> 5.005 | Observed jobs Science 5 -> 4 | Observed population 13 -> 12."+
            "\nCity rates cityId=1204 F536 -> F539 | Food net/t 33.457 -> 39.553 | Industry/t 145.2 -> 152.9 | Stability target (%) 60 -> 60.";
        string note=header+(extra?detail:"")+"\n- **[ERA STAR PROGRESS]**: Farmer "+(char)96+"30 -> 29/45"+(char)96+" (need "+
            (char)96+"+16"+(char)96+" L1/3) | EraStars="+(char)96+"4/7"+(char)96+" (live anytime via "+(char)96+"view_panel(tab=\"cultures\")"+(char)96+").";
        string body="SUCCESS: "+note;
        var primary=FlagJson(new{ActionId="purchase",ActionType=kind,OrderType=order,OrderResponse="Valid",PostOrderResponse="Valid",
            Succeeded=true,IsTimeout=false,PostOrderResponseValue=1,FailureCode=nil,EngineFailureFlags=nil,OutcomeKind=1,
            ObservedBuyout=tag,VerificationMessage=note});
        var w=new ActionWitness(30,1,1,4,539,kind,order,cmd,args,Player(false),Player(true),body,null){Primary=primary};
        var row=FlagEdit(primary,n=>{n["Turn"]=30;n["EmpireIndex"]=1;n["Round"]=4;n["Parameters"]=JsonNode.Parse(cmd.GetRawText());
            n["Outcome"]="Applied";n["ReceiptId"]="b1";n["ToolCallId"]="purchase";n["SubPhaseIndex"]=1;});
        var tool=FlagJson(new{Turn=30,EmpireIndex=1,SubPhaseIndex=1,Round=4,ProviderCallSequence=75,ToolCallId="purchase",
            ToolName="city_buyout",ArgumentsJson=args.GetRawText(),Succeeded=true,ReceiptId="b1",VerifiedActions=1,
            PendingVerification=false,OrderRows=1,Delivery=new{Schema=1,BodySha256=Digest(body),BodyChars=body.Length,
                InputFrame=536,ReturnedFrame=539,InputObservation=198,ReturnedObservation=199,
                InputCapturedAtUtc=Clock(false),ReturnedCapturedAtUtc=Clock(true)},
            Observation=new{Turn=30,EmpireIndex=1,GameId="synthetic",LoadId="one",InputFrame=536,ReturnedFrame=539,
                Input=new{UnavailableSections=Array.Empty<string>()},Returned=new{UnavailableSections=Array.Empty<string>()},
                ActionIds=new[]{"purchase"}}});
        return new(w,row,tool,Witness(false),Witness(true));
    }
    internal static void DirectPeopleBuildingControls(Action<bool,string> check)
    {
        var old=DirectPeopleExample();var full=DirectPeopleExample(true);
        void Test(DirectPeopleCase f,string tag,bool shown=true,bool target=true,string? state="Partial"){
            var w=f.W;var trial=new Trial(new TransitControl([f.Order],[f.Tool]));
            var first=FlagJson(new{SandboxFrame=536,Sha256=Digest(w.Before.GetRawText())});
            var last=FlagJson(new{SandboxFrame=539,Sha256=Digest(w.After.GetRawText())});
            trial.directByView[first.S("Sha256")]=f.First;trial.directByView[last.S("Sha256")]=f.Last;
            void Gate(string name,string key)=>trial.checks.Add(new(name,30,1,4,539,key,"Match","1","1"));
            Gate("ActionFrames","clock");Gate("OrderReceipt","native");Gate("OrderReceipt","receipt");Gate("ExecutionPair","pair");
            trial.CheckDirectPeopleBuilding(w,f.Order,f.Tool,0,1);
            var evidence=trial.checks.ToArray();
            var result=trial.DirectResult(w,first,last,evidence);
            trial.RecordOutcome(f.Order,f.Tool,0,0,w.Delivery,w.Body,result);
            bool head=state is "Match" or "Partial";
            check((evidence.Single(x=>x.Stage=="GameEffect").Status=="Match")==shown,"DirectBuild.Player."+tag);
            check((result.State=="Match")==target && (!target || result.Evidence=="NativeCensusJobsAndRetainedQueueWithDirectBuildingReceipt"),
                "DirectBuild.Native."+tag);
            check((evidence.SingleOrDefault(x=>x.Stage=="PurchaseIdentity")?.Status=="Match")==head &&
                evidence.SingleOrDefault(x=>x.Stage=="FeedbackFacts")?.Status==state,"DirectBuild.Delivery."+tag);
            check(trial.Specific(trial.outcomes.Single())==(state=="Match"),"DirectBuild.Grade."+tag);
        }
        Test(old,"old");Test(full,"extended",state:"Match");

        // A read alert can be part of the signed body. A verified old purchase
        // still has no added-building / rate detail, even with this alert.
        const string lead="State=\u0060ContenderRound\u0060, Attacker=Independent People \u0060Testers\u0060 (Minor #9, Peaceful) vs Defender=E1 (You)";
        const string loc="\u0060battleId=\"7011\"\u0060 @ (25,11)";
        string banner=Notice+loc+" ("+lead+", RetreatLocked=\u0060RetreatMidBattleForbiddenInFirstTurn\u0060)"+
            " => Call \u0060battle_command(battleId=\"7011\", action=\"move_unit\" | \"attack_unit\" | \"move_attack\" | \"swap_units\" | \"end_unit\" | \"end_round\")\u0060"+
            " Open view_panel(tab=\"military\", targetId=\"battle:7011\") for visible terrain, own units and phase orders. Choose one operation, then refresh.\n"+
            Detail+loc+" | "+lead+", Round=\u00601/6\u0060, VisibleUnits=[E1:Example[bu=2121]:Deployed@(25,11)], "+
            "Report=(Rounds=1,MaxRoundPerTurn=3,VisibleUnits=1/Kills=0,OwnSupports=0), Reinforcements=(OwnVisible=1,CanJoin=0), "+
            "BombardPreview=OnDemand(view_panel military bombard:<op>:<ownFormationId>:<unitId(s)>:<x>:<y>)\n\n";
        J AddBattle(J v)=>FlagEdit(v,n=>{
            n["Military"]=JsonNode.Parse(FlagJson(new{ActiveBattles=new[]{new{BattleGuid=7011,IsFinished=false,
                BattleState="ContenderRound",CurrentRound=1,MaximumRoundCount=6,BattleColumn=25,BattleRow=11,BattleTileIndex=861,
                AttackerEmpireIndex=9,DefenderEmpireIndex=1,AttackerIsWildlife=false,DefenderIsWildlife=false,
                ViewerTurn=new{OwnContenderVerified=true,BattleState="ContenderRound",EmpireIndex=1,ViewerRole="Defender"}}},
                VisibleForeignArmies=Array.Empty<object>()}).GetRawText());
            n["Diplomacy"]=JsonNode.Parse(FlagJson(new{MajorRelations=Array.Empty<object>(),
                KnownMinorFactions=new[]{new{MinorEmpireIndex=9,IsPeaceful=true,Name="Testers"}}}).GetRawText());});
        DirectPeopleCase Alert(DirectPeopleCase c,string prefix){
            var body=prefix+c.W.Body;
            return c with{W=c.W with{Before=AddBattle(c.W.Before),After=AddBattle(c.W.After),Body=body},
                Tool=FlagEdit(c.Tool,n=>{n["Delivery"]!["BodySha256"]=Digest(body);n["Delivery"]!["BodyChars"]=body.Length;})};
        }
        var notice=Alert(old,banner);var detailed=Alert(full,banner);
        Test(notice,"AlertEarlier");Test(detailed,"AlertExtended",state:"Match");
        Test(notice with{W=notice.W with{Delivery="LastBatch"}},"AlertNoReceiver",state:"LastBatch");
        Test(notice with{Tool=old.Tool},"AlertUnsigned",state:"UnboundBody");
        Test(detailed with{Tool=FlagEdit(detailed.Tool,n=>n["Delivery"]!["OrderText"]=new JsonObject())},
            "AlertOtherFrame",state:"UnboundBody");
        Test(notice with{Tool=FlagEdit(notice.Tool,n=>n["Delivery"]!["MovementAlert"]=new JsonObject())},
            "AlertMovement",state:"UnboundBody");
        Test(detailed with{W=detailed.W with{Before=full.W.Before}},"AlertNoFirst",state:"Mismatch");
        foreach(var (name,from,to) in new[]{
            ("Repeated",Notice,banner+Notice),("Header","battle:7011","battle:7012"),("Round","1/6","2/6"),
            ("Actor","Testers","Not Testers"),("Clock",", Round=",", Round=\u00601/6\u0060, Round="),
            ("Blank","\n\n","\n"),("Ends","\n\n"," another claim\n\n"),
            ("Head"," Choose one operation"," Choose two operations"),("Rank","vs Defender=E1","vs Defender=E2"),
            ("Payment","Report=(","Native payment 2 Population. Report=("),
            ("Identity","Report=(","Added infrastructure Fake | Report=("),("Doubled","Report=(","SUCCESS: Report=("),
            ("Costs","Report=(","City rates cityId=1204 Report=("),("Forbidden","Report=(","ERROR Report=("),
            ("Production","Report=(","Production reserve 0 -> 7 Report=("),("SecondLine","Report=(","\n  - Report=("),
            ("Control","Report=(","\u2028Report=("),("MixedLF","Report=(","\rReport=("),
            ("EarlyRole","RetreatMidBattleForbiddenInFirstTurn","Other"),("Tactics","attack_unit","instant"),
            ("Command","end_unit","end_battle"),("Visible","VisibleUnits=[","Unknown=["),
            ("Claim","Report=(","Report=(One), Report=("),("Identifier","Report=(","battleId=\"7011\" Report=("),
            ("BattlePage","battle_command","battle_missing"),("RemovedBinding","  - Telemetry: ","  - Missing: ")}){
            var corrupt=banner.Replace(from,to);if(corrupt==banner)throw new InvalidDataException("Alert control "+name);
            Test(Alert(full,corrupt),"Alert"+name,state:"Mismatch");
        }
        foreach(var (field,value) in new Dictionary<string,int>{{"BattleGuid",7012},{"AttackerEmpireIndex",8},
            {"CurrentRound",2},{"BattleColumn",24},{"MaximumRoundCount",5},{"DefenderEmpireIndex",2}}){
            var after=FlagEdit(detailed.W.After,n=>n["Military"]!["ActiveBattles"]![0]![field]=value);
            Test(detailed with{W=detailed.W with{After=after}},"AlertWrong"+field,state:"Mismatch");
        }
        var bad=FlagEdit(notice.W.Before,n=>n["Military"]!["ActiveBattles"]![0]!["ViewerTurn"]!["OwnContenderVerified"]=false);
        Test(notice with{W=notice.W with{Before=bad}},"AlertNotOwn",state:"Mismatch");
        var stale=FlagEdit(detailed.W.After,n=>n["Military"]!["ActiveBattles"]![0]!["ViewerTurn"]!["ViewerRole"]="Attacker");
        Test(detailed with{W=detailed.W with{After=stale}},"AlertRoleConflict",state:"Mismatch");
        var duplicate=FlagEdit(notice.W.After,n=>{var rows=n["Military"]!["ActiveBattles"]!.AsArray();rows.Add(rows[0]!.DeepClone());});
        Test(notice with{W=notice.W with{After=duplicate}},"AlertDuplicate",state:"Mismatch");
        foreach(var (label,from,to) in new[]{("Price","1 Population.","2 Population."),("WrongRate","39.553","39.552"),
            ("WrongHeader","+16","+17"),("WrongPurchase","#375","#376"),("WrongItem","Added infrastructure ","Added infrastructure Other")}){
            string body=full.W.Body.Replace(from,to),native=body[9..];
            if(body==full.W.Body)throw new InvalidDataException("Alert mutation "+label);
            Test(Alert(full with{W=full.W with{Body=body,Primary=FlagEdit(full.W.Primary,n=>n["VerificationMessage"]=native)},
                Order=FlagEdit(full.Order,n=>n["VerificationMessage"]=native)},banner),"AlertBad"+label,state:"Mismatch");
        }
        check(!IsAvailablePopulationDistrict(old.W) && !PeopleBuildingOrder(old.W) && !IsPopulationProject(old.W) &&
            !IsDirectPeopleBuilding(DirectDistrictExample().W),"DirectBuild.Distinct");
        foreach(string unrelated in new[]{"Extension_Test","Unit_11","Project_Test"})
            check(!IsDirectPeopleBuilding(old.W with{Parameters=FlagEdit(old.W.Parameters,n=>n["constructibleName"]=unrelated)}),
                "DirectBuild.Other."+unrelated);
        check(!IsDirectPeopleBuilding(old.W with{Kind="buyout_construction"}) &&
            !IsDirectPeopleBuilding(old.W with{Order="OrderBuyoutAvailableConstruction"}) &&
            !IsDirectPeopleBuilding(old.W with{Parameters=FlagEdit(old.W.Parameters,n=>n["currency"]="Money")}),
            "DirectBuild.NoCashOrHead");
        static JsonNode City(JsonNode n)=>n["Settlements"]![0]!;
        static JsonNode Entry(JsonNode n)=>City(n)["AvailableConstructions"]![0]!;
        static JsonNode Ledger(JsonNode n)=>City(n)["BuiltInfrastructures"]!;
        static JsonNode Queue(JsonNode n)=>City(n)["ConstructionQueue"]!;
        static JsonNode StampRow(JsonNode n)=>n["ObservedBuyout"]!;
        static JsonNode Jobs(JsonNode n)=>City(n)["Jobs"]!;
        static JsonNode Construction(JsonNode n)=>City(n)["Construction"]!;
        static JsonNode Items(JsonNode n)=>Construction(n)["Items"]!;
        void Fail(DirectPeopleCase c,string label)=>Test(c,label,false,false,null);
        foreach(var (name,edit) in new (string,Action<JsonNode>)[]{
            ("no-inventory",n=>City(n)["BuiltInfrastructuresObserved"]=false),
            ("already-there",n=>Ledger(n).AsArray().Add(new JsonObject{["DefinitionName"]=old.W.Args.S("item")})),
            ("ambiguous-quote",n=>City(n)["AvailableConstructions"]!.AsArray().Add(Entry(n).DeepClone())),
            ("position",n=>Entry(n)["IsPositionable"]=true),("unit",n=>Entry(n)["Category"]="Unit"),
            ("provider",n=>Entry(n)["ProviderEmpireIndex"]=3),("missing-provider",n=>Entry(n).AsObject().Remove("ProviderEmpireIndex")),
            ("shared",n=>Entry(n)["IsSharedParticipation"]=true),("not-available",n=>Entry(n)["IsAvailable"]=false),
            ("no-pop",n=>Entry(n)["CanBeBoughtOutWithPopulation"]=false),
            ("wrong-type",n=>Entry(n)["CanBeBoughtOutWithPopulation"]="unknown"),
            ("missing-flag",n=>Entry(n).AsObject().Remove("CanBeBoughtOutWithPopulation")),
            ("no-funds",n=>Entry(n)["CanAffordPopulationBuyout"]=false),
            ("no-order",n=>Entry(n)["CanAffordOrderPopulationBuyout"]=false),
            ("instant",n=>Entry(n)["PopulationInstantExact"]=1),("instant-display",n=>Entry(n)["PopulationInstantCost"]=1),
            ("price",n=>Entry(n)["BuyoutPopulationExact"]=2),("flags",n=>Entry(n)["FullFailureFlags"]="Invalid"),
            ("prior-id",n=>Queue(n)[0]!["ConstructionId"]=375),("occupied",n=>City(n)["CityFlags"]="Captured"),
            ("bad-position",n=>City(n)["Column"]=0),("seed",n=>n["Meta"]!["WorldSeed"]=2)
        })Fail(old with{W=old.W with{Before=FlagEdit(old.W.Before,edit)}},name);
        foreach(var (name,edit) in new (string,Action<JsonNode>)[]{
            ("not-built",n=>Ledger(n).AsArray().RemoveAt(5)),("wrong-building",n=>Ledger(n)[5]!["DefinitionName"]="Infrastructure_Other"),
            ("extra-building",n=>Ledger(n).AsArray().Add(new JsonObject{["DefinitionName"]="Infrastructure_Extra"})),
            ("changed-occurrence",n=>Ledger(n)[0]!["DefinitionName"]="Infrastructure_Other"),("duplicate",n=>Ledger(n).AsArray().Add(Ledger(n)[0]!.DeepClone())),
            ("hidden-inventory",n=>City(n)["BuiltInfrastructuresObserved"]=null),("camp",n=>City(n)["Status"]="Camp"),
            ("capture-bit",n=>City(n)["CityFlags"]="2"),("city-number",n=>City(n)["SettlementGuid"]=1205),
            ("other-seat",n=>n["Meta"]!["EmpireIndex"]=2),("other-game",n=>n["Meta"]!["GameId"]="other"),
            ("new-load",n=>n["Meta"]!["LoadId"]="other"),("other-turn",n=>n["Meta"]!["Turn"]=31),
            ("late",n=>n["Meta"]!["SeatObservationSequence"]=198),("incomplete",n=>n["UnavailableSections"]=new JsonArray("absent")),
            ("census",n=>City(n)["Population"]=13),("hidden-census",n=>City(n)["LiveMeasures"]!["ExactYields"]!["Population"]=null),
            ("queued",n=>City(n)["QueuedPopulation"]=1),("held",n=>City(n)["LiveMeasures"]!["InvestedPopulation"]=1),
            ("job-total",n=>City(n)["UiInputs"]!["AssignedPopulation"]=13),("idle",n=>City(n)["LiveMeasures"]!["UnemployedPopulation"]=1),
            ("staff",n=>City(n)["Workplaces"]![3]!["AssignedPopulation"]=5),("queue-length",n=>City(n)["ObservedConstructionQueueLength"]=2),
            ("queue-order",n=>{Queue(n)[0]!["ConstructionId"]=263;Queue(n)[1]!["ConstructionId"]=340;}),
            ("reused-head",n=>Queue(n)[0]!["ConstructionId"]=375),("other-head",n=>Queue(n)[0]!["DefinitionName"]="Extension_Other"),
            ("progress",n=>Queue(n)[0]!["InvestedProductionExact"]=30.4m),("cost",n=>Queue(n)[1]!["ProductionCostExact"]=90),
            ("changed-target",n=>Queue(n)[0]!["TargetColumn"]=22),("other-coin",n=>n["Economy"]!["MoneyStockRaw"]=38536),
            ("other-influence",n=>n["Economy"]!["InfluenceStockExact"]=464)
        })Fail(old with{W=old.W with{After=FlagEdit(old.W.After,edit)}},name);
        foreach(var (name,edit) in new (string,Action<JsonNode>)[]{
            ("unknown-receipt",n=>n["ObservedBuyout"]=null),("invalid-post",n=>n["PostOrderResponse"]="Invalid"),
            ("stale-id",n=>StampRow(n)["ActionId"]="other"),("wrong-town",n=>StampRow(n)["SettlementGuid"]=1205),
            ("wrong-def",n=>StampRow(n)["DefinitionName"]="Infrastructure_Demo_1"),
            ("completion-id-collision",n=>StampRow(n)["ConstructionId"]=340),("negative-site",n=>StampRow(n)["TileIndex"]=-1),
            ("mixed-payment",n=>StampRow(n)["MoneyPaidExact"]=0),("completion",n=>StampRow(n)["CompletionPopulationInvestedExact"]=0),
            ("omitted",n=>StampRow(n).AsObject().Remove("TileIndex")),("no-payment",n=>StampRow(n)["PopulationInvested"]=null),
            ("wrong-amount",n=>StampRow(n)["PopulationInvested"]=2),("project",n=>StampRow(n)["Project"]=new JsonObject()),
            ("incomplete-proof",n=>StampRow(n)["Completed"]=false),("wrong-mode",n=>StampRow(n)["HasBeenBuyWith"]="Money"),
            ("wrong-person",n=>StampRow(n)["ViewerEmpireIndex"]=2),("foreign-ticket",n=>StampRow(n)["LoadId"]="N")
        })Fail(old with{W=old.W with{Primary=FlagEdit(old.W.Primary,edit)},Order=FlagEdit(old.Order,edit)},name);
        foreach(var (name,edit) in new (string,Action<JsonNode>)[]{
            ("args-city",n=>n["cityId"]="1205"),("arg-extra",n=>n["x"]=8),("arg-mode",n=>n["mode"]="money"),
            ("available",n=>n["available"]=false),("item",n=>n["item"]="Infrastructure_Demo_1")
        }){
            J args=FlagEdit(old.W.Args,edit);
            Fail(old with{W=old.W with{Args=args},Tool=FlagEdit(old.Tool,n=>n["ArgumentsJson"]=args.GetRawText())},name);
        }
        foreach(var (name,edit) in new (string,Action<JsonNode>)[]{
            ("tool-id",n=>n["ToolCallId"]="different"),("tool-pending",n=>n["PendingVerification"]=true),
            ("duplicate-order",n=>n["OrderRows"]=2),("unverified",n=>n["VerifiedActions"]=0),
            ("wrong-action",n=>n["Observation"]!["ActionIds"]![0]="different"),("time",n=>n["Delivery"]!["InputObservation"]=199)
        })Fail(old with{Tool=FlagEdit(old.Tool,edit)},name);
        static SimulationWitness Mutate(SimulationWitness z,Action<JsonNode> change){
            var actual=FlagEdit(z.Actual,change);
            return z with{Actual=actual,NativeSha256=Digest(actual.GetRawText()),
                Snapshot=FlagEdit(z.Snapshot,n=>n["Seats"]![0]!["Simulation"]=JsonNode.Parse(actual.GetRawText()))};
        }
        foreach(var (name,edit) in new (string,Action<JsonNode>)[]{
            ("ledger",n=>City(n)["PopulationLedger"]=null),("wrong-viewer",n=>City(n)["PopulationLedger"]!["Viewer"]=2),
            ("invested",n=>City(n)["PopulationLedger"]!["Invested"]=1000),("population",n=>City(n)["PopulationLedger"]!["Population"]=13000),
            ("idle",n=>Jobs(n)["Idle"]=1000),("assigned",n=>Jobs(n)["Assigned"]=13),("scientists",n=>Jobs(n)["Science"]=5000),
            ("slots",n=>Jobs(n)["ScienceSlots"]=7000),("queue",n=>Construction(n)["Count"]=2),
            ("reserve",n=>Construction(n)["Reserve"]=5004),("empty-reserve",n=>Construction(n)["Reserve"]=null),
            ("wrong-queued-id",n=>Items(n)[0]!["Id"]=375),("wrong-cost",n=>Items(n)[0]!["Cost"]=180000),
            ("wrong-invested",n=>Items(n)[0]!["Invested"]=30000),("shared",n=>Items(n)[1]!["Shared"]=true),
            ("false-placement",n=>Items(n)[0]!["Placed"]=false),("missing-site",n=>Items(n)[0]!.AsObject().Remove("Placed")),
            ("funds",n=>n["Balances"]!["Money"]=38536),("wrong-owner",n=>n["Seat"]=0),("clock",n=>n["Frame"]=539),
            ("no-assignment",n=>City(n)["Assignment"]=null),("no-queue",n=>City(n)["Construction"]=null)
        })Test(old with{Last=Mutate(old.Last,edit)},"native-"+name,target:false);
        foreach(var (name,edit) in new (string,Action<JsonNode>)[]{
            ("load",n=>n["Load"]="other"),("revision",n=>n["Revision"]=-1),("readback",n=>n["PopulationReadback"]=0),
            ("after",n=>n["Utc"]="1970-01-01T00:03:01Z"),("overlap",n=>n["BeganUtc"]="1970-01-01T00:00:10Z")
        })Test(old with{Last=old.Last with{Snapshot=FlagEdit(old.Last.Snapshot,edit)}},"native-"+name,target:false);
        Test(old with{Last=old.Last with{NativeSha256=Digest("other")}},"native-hash",target:false);
        Test(old with{Tool=FlagEdit(old.Tool,n=>n["Delivery"]!["BodySha256"]=Digest("oops"))},"wrong-body",state:"UnboundBody");
        Test(old with{W=old.W with{Delivery="LastBatch"}},"no-later",state:"LastBatch");
        foreach(var (label,from,to) in new[]{("payment","payment 1","payment 2"),("wrong-current-job","Science 4/6","Science 5/6"),
            ("other-city","cityId=1204","cityId=1208"),("wrong-head","Head [0]","Head [1]"),
            ("other-order","#375","#376"),("wrong-building","Added infrastructure","Missing infrastructure"),
            ("wrong-queue","3 items","2 items"),("reserve","5.005","30.3"),("wrong-job-change","Science 5 -> 4","Science 4 -> 5"),
            ("payment-as-total","13 -> 12","13 -> 11"),("rates","39.553","39.552"),
            ("star","+16","+15"),("appended","Queue order","Other outcome\nQueue order")}){
            var body=full.W.Body.Replace(from,to);string native=body[9..];
            check(body!=full.W.Body,"DirectBuild.Mutation."+label);
            Test(full with{W=full.W with{Body=body,Primary=FlagEdit(full.W.Primary,n=>n["VerificationMessage"]=native)},
                Order=FlagEdit(full.Order,n=>n["VerificationMessage"]=native),Tool=FlagEdit(full.Tool,n=>{
                    n["Delivery"]!["BodySha256"]=Digest(body);n["Delivery"]!["BodyChars"]=body.Length;})},
                    "changed-"+label,state:"Mismatch");
        }
    }
}
