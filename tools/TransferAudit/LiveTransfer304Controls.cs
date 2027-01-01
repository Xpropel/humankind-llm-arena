using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void LiveTransfer304Controls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        static J Data(object value)=>JsonSerializer.SerializeToElement(value);
        void C(bool pass,string id)=>check(pass,"LiveTransfer304."+id);

        // 1. LateCityQueueForecast: 9 cities (with empty & shared skipped) + 10 buyoutable heads truncation (8/10 + omitted) + 0-head empty result.
        {
            decimal cash=11687.821m;
            object MakeCity(int id,string nm,string status,bool able,string? cat,int qid,decimal? cost){
                object[] q=cat==null
                    ?Array.Empty<object>()
                    :cat=="EmpireWideConstructionParticipation"
                        ?new object[]{new{DefinitionName="EmpireWideConstructionParticipation_Space",ConstructionId=qid,QueueIndex=0,Category=cat,
                            FailureFlags="None",TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1,BuyoutMoneyExact=(decimal?)null,BuyoutMoneyCost=(decimal?)null,
                            Presentation=new{MoneyAllowed=false,MoneyAffordable=false,Frozen=false,FailureFlags="None"}}}
                        :new object[]{new{DefinitionName="LandUnit_Tank",ConstructionId=qid,QueueIndex=0,Category=cat,
                            FailureFlags="None",TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1,BuyoutMoneyExact=cost,BuyoutMoneyCost=cost,
                            Presentation=new{MoneyAllowed=true,MoneyAffordable=cash>=cost!.Value,Frozen=false,FailureFlags="None"}}};
                return new{SettlementGuid=id,OwnerEmpireIndex=2,Status=status,Name=nm,IsAbleToProduce=able,
                    ObservedConstructionQueueLength=q.Length,ConstructionQueue=q};
            }
            var mixed=Data(new{
                Meta=new{Turn=100,EmpireIndex=2,SandboxFrame=10552,GameId="g304",LoadId="l304",WorldWidth=153,WorldHeight=86},
                Settlements=new[]{
                    MakeCity(2309,"Memphis","City",true,"Unit",2624,18459m),
                    MakeCity(2942,"Thebes","City",true,"Unit",2625,18459m),
                    MakeCity(3521,"Pataliputra","City",true,"Unit",2603,9115m),
                    MakeCity(5625,"Parisius","City",true,"Unit",2604,2397m),
                    MakeCity(8265,"Hanseong","City",true,"Unit",2571,6558m),
                    MakeCity(8975,"Tokyo","City",true,"Unit",2626,14123m),
                    MakeCity(9980,"Osaka","City",true,"Unit",2627,1981m),
                    MakeCity(10018,"Yokohama","City",true,"Unit",2628,1981m),
                    MakeCity(10022,"Kobe","City",true,"Unit",2629,1981m),
                    MakeCity(10050,"EmptyTown","City",true,null,0,null),
                    MakeCity(10060,"SharedTown","City",true,"EmpireWideConstructionParticipation",2630,null),
                    MakeCity(10070,"CampOne","Camp",true,null,0,null)
                }});
            string? f9=LateCityQueueForecast(mixed,100,2,10552,cash,true);
            C(f9!=null && f9.EndsWith(" | 8/9 estimates shown. 1 omitted (1 within funds).",StringComparison.Ordinal),
                "LateForecast.Truncated9Positive");
            var corruptShared=edit(mixed,n=>n["Settlements"]![10]!["ConstructionQueue"]![0]!["BuyoutMoneyExact"]=50);
            C(LateCityQueueForecast(corruptShared,100,2,10552,cash,true)==null,"LateForecast.CorruptSharedRejected");
            var wrongAfford=edit(mixed,n=>n["Settlements"]![0]!["ConstructionQueue"]![0]!["Presentation"]!["MoneyAffordable"]=true);
            C(LateCityQueueForecast(wrongAfford,100,2,10552,cash,true)==null,"LateForecast.WrongAffordableRejected");

            var zeroBuyout=Data(new{
                Meta=new{Turn=89,EmpireIndex=3,SandboxFrame=4277,GameId="g304",LoadId="l304",WorldWidth=153,WorldHeight=86},
                Settlements=new[]{
                    new{SettlementGuid=2398,OwnerEmpireIndex=3,Status="City",Name="San Lorenzo",IsAbleToProduce=true,
                        ObservedConstructionQueueLength=1,ConstructionQueue=new object[]{
                            new{DefinitionName="EmpireWideConstructionParticipation_Space",ConstructionId=100,QueueIndex=0,
                                Category="EmpireWideConstructionParticipation",FailureFlags="None",TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1,
                                BuyoutMoneyExact=(decimal?)null,BuyoutMoneyCost=(decimal?)null,
                                Presentation=new{MoneyAllowed=false,MoneyAffordable=false,Frozen=false,FailureFlags="None"}}}},
                    new{SettlementGuid=9861,OwnerEmpireIndex=3,Status="City",Name="Istanbul",IsAbleToProduce=true,
                        ObservedConstructionQueueLength=0,ConstructionQueue=Array.Empty<object>()}
                }});
            C(LateCityQueueForecast(zeroBuyout,89,3,4277,7742.443m,true)=="","LateForecast.ZeroBuyoutAllowedEmpty");
            C(LateCityQueueForecast(zeroBuyout,89,3,4277,7742.443m,false)==null,"LateForecast.ZeroBuyoutBlockedWhenDisallowed");
        }

        // 2. AttachmentSciencePreLead positive & negative controls.
        {
            var view=Data(new{Technology=new{ResearchStockExact=0m,Queue=new[]{new{QueueIndex=0,DefinitionName="Technology_Era6_24"}}}});
            C(AttachmentSciencePreLead(view,"- **Updated this turn** ScienceStock=0, Research=Technology_Era6_24"),"AttachScienceLead.Positive");
            C(!AttachmentSciencePreLead(view,"- **Updated this turn** ScienceStock=1, Research=Technology_Era6_24"),"AttachScienceLead.WrongStockRejected");
            C(!AttachmentSciencePreLead(view,"- **Updated this turn** ScienceStock=0, Research=Technology_Era6_99"),"AttachScienceLead.WrongTechRejected");
            C(!AttachmentSciencePreLead(view,"- **Updated this turn** Money=7910.443"),"AttachScienceLead.MoneyRejected");
        }

        // 3. SharedPlacement NationalProject carry-over InvestedExact > 0 vs Wonder strict InvestedExact == 0.
        {
            static J PlacementView(bool post,string defName,bool isWonder,decimal inv,decimal cost){
                var offer=new{DefinitionName=defName,IsAvailable=true,IsPositionable=true,
                    IsEmpireWideConstruction=true,IsArtificialWonder=isWonder,IsSharedParticipation=false};
                var city=new{SettlementGuid=5625,Status="City",Name="Parisius",
                    ObservedConstructionQueueLength=1,
                    ConstructionQueue=new[]{new{ConstructionId=2052,QueueIndex=0,DefinitionName="Extension_Era6_Japan",TargetTileIndex=6850}},
                    AvailableConstructions=new[]{offer}};
                var hex=new{TileIndex=7310,Column=119,Row=47,TerritoryIndex=180,VisibilityState="LiveVisible"};
                var terr=new{TerritoryIndex=180,OwnerEmpireIndex=2,SettlementGuid=5625};
                string part="EmpireWideConstructionParticipation_"+defName;
                var ewcs=post
                    ?new object[]{new{EmpireIndex=2,IsAllocated=true,DefinitionName=defName,TileIndex=7310,
                        Status="InConstruction",VisibleSiteOnly=false,IsFrozen=false,
                        ProjectReference=new string('a',64),CostExact=cost,InvestedExact=inv,
                        ProductionGainPerTurnExact=0m,ParticipantsObserved=true,
                        ParticipatingSettlementGuids=Array.Empty<ulong>(),ParticipationDefinitionName=part}}
                    :Array.Empty<object>();
                return Data(new{
                    Meta=new{Turn=80,EmpireIndex=2,WorldWidth=153,WorldHeight=86,SandboxFrame=post?968:965},
                    Settlements=new[]{city},
                    Map=new{ExploredHexTiles=new[]{hex},ExploredTerritories=new[]{terr}},
                    WondersAndProjects=new{EmpireWideConstructions=ewcs}});
            }
            ActionWitness MakeSiteWitness(string defName,bool isWonder,decimal inv,decimal cost,string printedInv){
                var b=PlacementView(false,defName,isWonder,inv,cost);
                var f=PlacementView(true,defName,isWonder,inv,cost);
                string part="EmpireWideConstructionParticipation_"+defName;
                string body=$"SUCCESS Queue edits confirmed. Attempted 1/1. Matched replies 1.\nConfirmed start_empire_wide_construction in frame 968. Observations=1.\n"+
                    $"Shared site | F965 -> F968 | E2 | city 5625 | {defName} at (119,47) | InConstruction | invested {printedInv}/{Number(cost)} | "+
                    "participants 0 | rate 0/t | timer unavailable | Queue unchanged. Placement confirmed. This city has no participation row. Check the city's current project catalog before contributing.";
                return new ActionWitness(80,2,1,2,968,PlaceShared,PlaceNative,
                    Data(new{settlementGuid="5625",constructibleName=defName,tileIndex="7310"}),
                    Data(new{cityId="5625",op="start_shared",item=defName,x=119,y=47}),b,f,body,null);
            }
            var npW=MakeSiteWitness("Extension_NationalProject_SpaceRace_Level2",false,1012.6m,5063m,"1012.6");
            var npSite=EmptyPlacement(npW);
            C(npSite.Known(),"SharedPlacement.NationalProjectCarryOverPositive");
            C(SitePrinted(npW,npSite),"SharedPlacement.NationalProjectCarryOverPrinted");
            var npWrongPrint=MakeSiteWitness("Extension_NationalProject_SpaceRace_Level2",false,1012.6m,5063m,"0");
            C(!SitePrinted(npWrongPrint,npSite),"SharedPlacement.NationalProjectWrongPrintedRejected");
            var npFull=MakeSiteWitness("Extension_NationalProject_SpaceRace_Level2",false,5063m,5063m,"5063");
            C(!EmptyPlacement(npFull).Known(),"SharedPlacement.NationalProjectFullInvestedRejected");
            var wonderCarry=MakeSiteWitness("Extension_ArtificialWonder_Era3_AngkorWat",true,200m,1000m,"200");
            C(!EmptyPlacement(wonderCarry).Known(),"SharedPlacement.WonderCarryOverRejected");
            // DirectPlacement native check
            J Sim(bool post,string defName,decimal inv,decimal cost)=>Data(new{
                Seat=2,ProjectReadback=1,
                Projects=post
                    ?new object[]{new{Observed=new{VerifiedSlot=true,Seat=2,Project=defName,
                        Participation="EmpireWideConstructionParticipation_"+defName,Tile=7310,
                        Status="InConstruction",Cost=(int)(cost*1000),Invested=(int)(inv*1000)},
                        Contributors=Array.Empty<ulong>()}}
                    :Array.Empty<object>()});
            C(DirectPlacement(Sim(false,"Extension_NationalProject_SpaceRace_Level2",1012.6m,5063m),
                Sim(true,"Extension_NationalProject_SpaceRace_Level2",1012.6m,5063m),npSite,2,1000),
                "SharedPlacement.NationalProjectNativeMatch");
            C(!DirectPlacement(Sim(false,"Extension_NationalProject_SpaceRace_Level2",1012.6m,5063m),
                Sim(true,"Extension_NationalProject_SpaceRace_Level2",0m,5063m),npSite,2,1000),
                "SharedPlacement.NationalProjectNativeMismatchRejected");
        }

        // 4. ExtractorBattleAlertPrefix: authenticated live major battle alert vs forged / leaking / non-contender alert.
        {
            static J BattleView(int frame,string bid,string state,int att,int def,int col,int row,bool finished,bool verified)=>Data(new{
                Meta=new{Turn=100,EmpireIndex=2,SandboxFrame=frame,WorldWidth=153,WorldHeight=86},
                Military=new{ActiveBattles=new[]{new{BattleGuid=ulong.Parse(bid),IsFinished=finished,BattleState=state,
                    AttackerEmpireIndex=att,DefenderEmpireIndex=def,BattleColumn=col,BattleRow=row,
                    ViewerTurn=new{EmpireIndex=2,BattleState=state,OwnContenderVerified=verified}}}}});
            string alert="- **[LIVE SIMULTANEOUS-TURN ACTIVE BATTLE ALERT]**: **[HARD LOCK | Active Battle]** `battleId=\"10582\"` @ (75,21) (State=`Deployment`, Attacker=E2 (You) vs Defender=E1 (Mughals)) => Open view_panel(tab=\"military\", targetId=\"battle:10582\").\n"+
                "  - Telemetry: `battleId=\"10582\"` @ (75,21) | State=`Deployment`, Attacker=E2 (You) vs Defender=E1 (Mughals), Round=`unknown/12`\n\n";
            string core="SUCCESS: Native completion confirmed for Extension_Base_Strategic01 in settlement 8975 using Money. Native payment 49 Money, 0 Influence.";
            var bw=new ActionWitness(100,2,1,6,10252,"buyout_available_construction","OrderBuyoutAvailableConstruction",
                Data(new{}),Data(new{}),BattleView(10249,"10582","Deployment",2,1,75,21,false,true),
                BattleView(10252,"10582","Deployment",2,1,75,21,false,true),alert+core,null);
            C(ExtractorBattleAlertPrefix(bw,alert+core,out var stripped) && stripped==core,"ExtractorAlert.LiveMajorPositive");
            C(ExtractorBattleAlertPrefix(bw,core,out var plain) && plain==core,"ExtractorAlert.PlainSuccessPositive");
            C(!ExtractorBattleAlertPrefix(bw,alert.Replace("10582","99999")+core,out _),"ExtractorAlert.ForgedBattleIdRejected");
            C(!ExtractorBattleAlertPrefix(bw,alert.Replace("(75,21)","(74,21)")+core,out _),"ExtractorAlert.WrongCoordsRejected");
            C(!ExtractorBattleAlertPrefix(bw,alert.Replace("Deployment","ContenderRound")+core,out _),"ExtractorAlert.WrongStateRejected");
            C(!ExtractorBattleAlertPrefix(bw,alert.Replace("Round=","Money=")+core,out _),"ExtractorAlert.PaymentLeakRejected");
            var finW=bw with{After=BattleView(10252,"10582","Deployment",2,1,75,21,true,true)};
            C(!ExtractorBattleAlertPrefix(finW,alert+core,out _),"ExtractorAlert.FinishedBattleRejected");
            var thirdParty=bw with{Before=BattleView(10249,"10582","Deployment",0,1,75,21,false,true),
                After=BattleView(10252,"10582","Deployment",0,1,75,21,false,true)};
            C(!ExtractorBattleAlertPrefix(thirdParty,alert+core,out _),"ExtractorAlert.NonContenderRejected");
        }

        // 5. DeniedMapReplay zero-source open-border replay (no [Actor] line) vs closed-border (requires [Actor]).
        {
            J MapView(bool canCross){
                var actor=new{ArmyGuid=10235,OwnerEmpireIndex=2,TileIndex=22*153+82,Column=82,Row=22,
                    SpawnType="Land",IsTrespassing=false,CanMoveOnWater=false,
                    OwnCondition=new{OwnRosterVerified=true,CanTrespass=false,TrespassingDemilitarized=false}};
                var orig=new{TileIndex=22*153+82,Column=82,Row=22,TerritoryIndex=145,VisibilityState="LiveVisible",
                    IsWater=false,DistrictName="",IsFortified=(bool?)null,VisibleArmyGuid=10235UL,
                    Neighbors=new[]{new{TileIndex=22*153+83}}};
                var dest=new{TileIndex=22*153+79,Column=79,Row=22,TerritoryIndex=146,VisibilityState="LiveVisible",
                    IsWater=false,DistrictName="",IsFortified=(bool?)null,VisibleArmyGuid=0,
                    NodeFlags="CanGoThrough, Stoppable"};
                var t0=new{TerritoryIndex=145,OwnerEmpireIndex=2};
                var t1=new{TerritoryIndex=146,OwnerEmpireIndex=1};
                var rel=new{OtherEmpireIndex=1,ViewerAccess=new{ViewerEmpireIndex=2,PartnerEmpireIndex=1,
                    CanCrossTerritory=canCross,CanCrossCity=false}};
                return Data(new{
                    Meta=new{Turn=98,EmpireIndex=2,WorldWidth=153,WorldHeight=86,NumberOfMajorEmpires=4},
                    Military=new{OwnArmies=new[]{actor},VisibleForeignArmies=Array.Empty<object>(),ActiveBattles=Array.Empty<object>()},
                    Settlements=Array.Empty<object>(),
                    Map=new{HexTilesIncluded=true,ExploredHexTiles=new object[]{orig,dest},ExploredTerritories=new[]{t0,t1}},
                    Diplomacy=new{MajorRelations=new[]{rel}}});
            }
            var vOpen=MapView(true);
            C(RefusedMapFacts(vOpen,vOpen.P("Military").P("OwnArmies")[0],vOpen.P("Map").P("ExploredHexTiles")[0],
                vOpen.P("Map").P("ExploredHexTiles")[1],true,out var openDetail) &&
              openDetail==" Current map observations: [Destination] Destination territory E1 ViewerAccess.CanCrossTerritory=True.",
              "DeniedMapReplay.OpenBorderNoActorLine");
            var vClosed=MapView(false);
            C(RefusedMapFacts(vClosed,vClosed.P("Military").P("OwnArmies")[0],vClosed.P("Map").P("ExploredHexTiles")[0],
                vClosed.P("Map").P("ExploredHexTiles")[1],true,out var closedDetail) &&
              closedDetail.Contains("[Actor] own trespass flags:",StringComparison.Ordinal),
              "DeniedMapReplay.ClosedBorderStillEmitsActorLine");
        }

        // 6. CashRecruitment Garrison spawn (Extension_Base_Military) positive & non-Garrison / wrong-tile negative controls.
        {
            const string cmd="buyout_available_construction",order="OrderBuyoutAvailableConstruction",name="LandUnit_Era6_Common_HelicopterGunships";
            J Frame(bool pre,string distDef,bool includeDist){
                int n=pre?53:51;
                var meta=new{WorldWidth=153,WorldHeight=86,GameId="G",LoadId="L",IsAlive=true,EmpireIndex=2,Turn=96,
                    SandboxFrame=pre?8505:8508,SeatObservationSequence=pre?1316:1317,
                    CapturedAtUtc=pre?"2026-12-31T11:15:19Z":"2026-12-31T11:15:21Z"};
                var cond=new{OwnRosterVerified=true,HasGoToAction=false,IsLockedByBattle=false};
                var units=pre
                    ?new object[]{new{UnitGuid=10301,DefinitionName="LandUnit_Rifles",MovementRatioExact=0m,MovementRatio=0,HealthRatio=1}}
                    :new object[]{
                        new{UnitGuid=10301,DefinitionName="LandUnit_Rifles",MovementRatioExact=0m,MovementRatio=0,HealthRatio=1},
                        new{UnitGuid=10547,DefinitionName=name,MovementRatioExact=0m,MovementRatio=0,HealthRatio=1}};
                var army=new{ArmyGuid=10304,OwnerEmpireIndex=2,TileIndex=6870,Column=138,Row=44,OwnCondition=cond,
                    GoToDestinationTileIndex=(int?)null,UnitsTotalCount=units.Length,Units=units};
                var coin=new{FixedPointScale=1000,MoneyStockRaw=pre?16849564:11193564,MoneyStockExact=pre?16849.564m:11193.564m,
                    InfluenceStockRaw=9000,InfluenceStockExact=9m};
                var jobs=new[]{"Food","Money","Science","Industry"}.Select((key,i)=>new{WorkplaceType=key,AssignedPopulation=i==0?n:0,MaxSlots=60});
                var item=new{DefinitionName=name,IsPositionable=false,Category="Unit",IsAvailable=true,OrderMoneyBuyoutExact=5656m,PopulationInstantExact=2m};
                var dists=includeDist
                    ?new object[]{new{DistrictGuid=8361,DefinitionName=distDef,TileIndex=6870,Column=138,Row=44}}
                    :Array.Empty<object>();
                var city=new{SettlementGuid=8265,Status="City",TileIndex=6101,Column=134,Row=39,MainTerritoryIndex=237,
                    AttachedTerritoryIndices=new[]{237},Name="Hanseong",Population=n,QueuedPopulation=0,
                    ObservedConstructionQueueLength=0,ConstructionQueue=Array.Empty<object>(),Districts=dists,
                    LiveMeasures=new{ExactYields=new{Population=n},QueuedPopulation=0,InvestedPopulation=0},
                    Workplaces=jobs,UiInputs=new{AssignedPopulation=n},AvailableConstructions=new[]{item}};
                var hex=new{Column=138,Row=44,TileIndex=6870,TerritoryIndex=237,VisibilityState="LiveVisible",
                    VisibleDistrictGuid=includeDist?8361UL:0UL,VisibleArmyGuid=10304UL};
                return Data(new{Meta=meta,Military=new{OwnArmies=new[]{army}},Economy=coin,
                    Settlements=new[]{city},Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{hex}},UnavailableSections=Array.Empty<string>()});
            }
            var tag=new{GameId="G",LoadId="L",Turn=96,ViewerEmpireIndex=2,ActionId="a96",OrderType=order,SettlementGuid=8265,
                ConstructionId=2557,DefinitionName=name,HasBeenBuyWith="Money",OrderCurrencyType="Money",Completed=true,HasBeenBoughtOut=true,
                MoneyPaidExact=5656m,InfluencePaidExact=0m,CompletionPopulationInvestedExact=2m,FailureFlags="None"};
            var primary=Data(new{Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                EngineFailureFlags=Array.Empty<string>(),OrderType=order,ActionId="a96",ActionType=cmd,
                IsTimeout=false,FailureCode="",OutcomeKind=1,ObservedBuyout=tag});
            ActionWitness MakeW(string distDef,bool includeDist)=>new(96,2,1,8,8508,cmd,order,
                Data(new{settlementGuid="8265",currency="Money",constructibleName=name}),
                Data(new{cityId="8265",item=name,mode="money",available=true}),
                Frame(true,distDef,includeDist),Frame(false,distDef,includeDist),"",null){Primary=primary};
            var okGarrison=ReadCashRecruit(MakeW("Extension_Base_Military",true));
            C(okGarrison is {Joined:true,Army:"10304",Unit:"10547",Tile:6870,X:138,Y:44},"CashRecruit.GarrisonSpawnPositive");
            C(ReadCashRecruit(MakeW("Extension_Base_Science",true))==null,"CashRecruit.NonGarrisonDistrictRejected");
            C(ReadCashRecruit(MakeW("Extension_Base_Military",false))==null,"CashRecruit.UnlistedTileRejected");
        }

        // 7. UnconfirmedSiteStopPair: pre-dispatch 2-row InvalidWonderPlacementSite / PlacementUnverified vs order-bearing / forged reject.
        {
            string sha=new string('a',64);
            J Tool(string id,string err,int orderRows)=>Data(new{Turn=17,EmpireIndex=0,Round=6,ProviderCallSequence=12,
                ToolName="city_queue",ToolCallId=id,ErrorCode=err,Succeeded=false,PendingVerification=false,IsEndTurnGate=false,
                OrderRows=orderRows,VerifiedActions=0,ReceiptId=(string?)null,Observation=(object?)null,
                Delivery=new{Schema=1,InputFrame=42,ReturnedFrame=42,InputObservation=7,ReturnedObservation=7,
                    InputCapturedAtUtc="2030-01-01T00:00:00.1000000+00:00",ReturnedCapturedAtUtc="2030-01-01T00:00:00.1000000+00:00"}});
            J Row(int seq,string stage,string disp,bool dedup,string aid,string act,string nat,string path,string utc)=>Data(new{
                Seq=seq,TimestampUtc=utc,Turn=17,Seat=0,SandboxFrame=42,Stage=stage,ToolName="city_queue",
                ActionType=act,ActionId=aid,Sha256=sha,Bytes=4096,RelativePath=path,Deduplicated=dedup,
                BatchId=aid,ItemIndex=1,BatchTotal=1,NativeOrder=nat,Disposition=disp});
            var tGood=Tool("c_1","InvalidWonderPlacementSite",0);
            var viewsGood=new[]{
                Row(1,"pre_action","pre_action",false,"c_1_0","start_empire_wide_construction","OrderStartEmpireWideConstruction",
                    "action_views/T0017_E0_seq0001_pre_action.json","2030-01-01T00:00:00.2000000+00:00"),
                Row(2,"post_unsubmitted","not_submitted",true,"c_1_0","start_empire_wide_construction","OrderStartEmpireWideConstruction",
                    "action_views/T0017_E0_seq0001_pre_action.json","2030-01-01T00:00:00.4000000+00:00")};
            C(UnconfirmedSiteStopPair(tGood,new[]{tGood},Array.Empty<J>(),viewsGood)!=null,"UnconfirmedSiteStop.WonderPairPositive");
            var tOrder=Tool("c_1","InvalidWonderPlacementSite",1);
            C(UnconfirmedSiteStopPair(tOrder,new[]{tOrder},Array.Empty<J>(),viewsGood)==null,"UnconfirmedSiteStop.NonZeroOrderRowsRejected");
            var ord=Data(new{ToolCallId="c_1",ActionId="c_1_0"});
            C(UnconfirmedSiteStopPair(tGood,new[]{tGood},new[]{ord},viewsGood)==null,"UnconfirmedSiteStop.ExistingOrderRejected");

            // A reused observation must resolve to its original verified row.
            var tDedup=Tool("c_2","PlacementUnverified",0);
            var viewsDedup=new[]{
                Row(1,"post_settle","confirmed",false,"prior_0","buyout_available_construction","OrderBuyoutAvailableConstruction",
                    "action_views/T0017_E0_seq0001_post_settle.json","2030-01-01T00:00:00.0000000+00:00"),
                Row(2,"pre_action","pre_action",true,"c_2_0","enqueue_construction","OrderEnqueueConstructible",
                    "action_views/T0017_E0_seq0001_post_settle.json","2030-01-01T00:00:00.2000000+00:00"),
                Row(3,"post_unsubmitted","not_submitted",true,"c_2_0","enqueue_construction","OrderEnqueueConstructible",
                    "action_views/T0017_E0_seq0001_post_settle.json","2030-01-01T00:00:00.4000000+00:00")};
            C(UnconfirmedSiteStopPair(tDedup,new[]{tDedup},Array.Empty<J>(),viewsDedup)!=null,"UnconfirmedSiteStop.DedupPlacementPositive");
            var badHash=edit(viewsDedup[0],n=>n["Sha256"]=new string('0',64));
            C(UnconfirmedSiteStopPair(tDedup,new[]{tDedup},Array.Empty<J>(),new[]{badHash,viewsDedup[1],viewsDedup[2]})==null,
                "UnconfirmedSiteStop.DedupOriginMismatchRejected");
        }
    }
}
