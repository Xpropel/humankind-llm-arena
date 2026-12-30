using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static GameActionResultDto NativeBuyoutTicket17(EmpireCompleteHumanView view,GameActionCommandDto cmd,
        ulong construction,string definition,int? tile,string native)
    {
        string mode=cmd.Parameters["currency"];
        return new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,OrderResponse="Valid",
            Succeeded=true,OrderType=native,PostOrderResponse="Valid",ObservedBuyout=new(){
                ActionId=cmd.ActionId,ViewerEmpireIndex=view.Meta.EmpireIndex,GameId=view.Meta.GameId,LoadId=view.Meta.LoadId,
                Turn=view.Meta.Turn,SettlementGuid=ulong.Parse(cmd.Parameters["settlementGuid"]),ConstructionId=construction,
                DefinitionName=definition,TileIndex=tile,OrderType=native,OrderCurrencyType=mode=="Population"?null:mode,
                HasBeenBuyWith=mode,HasBeenBoughtOut=true,Completed=true,FailureFlags="None"}};
    }

    private static void RunBuyoutReceipt17Tests(Action<string,Action> Run)
    {
        RunForestReceipt282Tests(Run);
        RunPendingQueue19Tests(Run);
        RunProjectDirect53Tests(Run);
        Run("SR37 population project receipt binds parent tile, local head, retained district and census",()=>
        {
            const string parent="Extension_ArtificialWonder_Era1_TempleOfArtemis";
            const string child="Extension_ArtificialWonderParticipation_Era1_TempleOfArtemis";
            const string order="OrderBuyoutConstructionWithPopulationAt";
            var v=FieldView(0);var z=FieldView(0);
            foreach(var frame in new[]{v,z})
            {
                frame.Meta.BridgeVersion="0.6.20";frame.Meta.Turn=24;
                frame.Settlements=[new(){SettlementGuid=776,Status="City",Population=13,
                    ObservedConstructionQueueLength=1,ConstructionQueue=[new(){QueueIndex=0,ConstructionId=156,
                        DefinitionName="Other",TargetTileIndex=-1}]}];
            }
            v.Meta.SandboxFrame=4275;z.Meta.SandboxFrame=4278;
            var city=v.Settlements[0];city.Population=16;city.ObservedConstructionQueueLength=2;
            city.ConstructionQueue[0].QueueIndex=1;
            city.ConstructionQueue.Insert(0,new(){QueueIndex=0,ConstructionId=182,DefinitionName=child,ProductionCostExact=245m,InvestedProductionExact=133.9m,
                TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1,Category="EmpireWideConstructionParticipation",BuyoutPopulationExact=3m,
                Presentation=new(){PopulationButtonVisible=true,PopulationAllowed=true,PopulationAffordable=true}});
            var project=new EmpireWideConstructionDto{IsFrozen=false,DefinitionName=parent,ParticipationDefinitionName=child,
                ParticipantsObserved=true,ParticipatingSettlementGuids=[776],EmpireIndex=0,VisibleSiteOnly=false,
                IsAllocated=true,Status="InConstruction",InvestedExact=133.9m,CostExact=245m,TileIndex=12};
            v.WondersAndProjects.EmpireWideConstructions=[project];
            var cmd=new GameActionCommandDto{ActionType="buyout_construction",ActionId="buy",Parameters=new(){
                ["constructionId"]="182",["constructionIndex"]="0",["settlementGuid"]="776",["currency"]="Population"}};
            var live=new GameActionResultDto{ActionType=cmd.ActionType,ActionId=cmd.ActionId,OrderType=order,
                Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid"};
            var req=new GameActionBatchRequest{ExpectedTurn=24,Commands=[cmd]};
            var reply=new GameActionBatchResponse{Turn=24,EmpireIndex=0,TotalCommands=1,SucceededCount=1,Results=[live]};
            (OrderOutcomeKind Outcome,string Feedback) Read()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,live,v,z);
            bool Done()=>Read().Outcome==OrderOutcomeKind.Applied;
            Assert(Read().Outcome==OrderOutcomeKind.PendingOrUnverified,
                "The population drop and a vanished queue row were accepted without the native event.");
            var proof=new OwnBuyoutCompletionDto{ActionId=cmd.ActionId,OrderType=order,ViewerEmpireIndex=0,
                Turn=24,SettlementGuid=776,ConstructionId=182,DefinitionName=child,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,
                PopulationInvested=3,Project=new(){DefinitionName=parent,BuyOutType="Population",Status="Finished",
                    FailureFlags="None",PopulationBoughtOutPaidExact=3m}};
            live.ObservedBuyout=proof;live.PostOrderResponseValue=1;
            foreach(var frame in new[]{v,z})
            {
                bool initial=ReferenceEquals(v,frame);
                var m=frame.Meta;m.IsAlive=true;m.WorldSeed=null;m.WorldWidth=10;m.WorldHeight=5;
                m.SeatObservationSequence=initial?3:4;
                m.CapturedAtUtc=DateTimeOffset.Parse(initial?"2026-12-01T12:00:00Z":"2026-12-01T12:00:01Z");
                var own=frame.Settlements[0];own.TileIndex=11;own.Row=1;own.Column=1;own.QueuedPopulation=0;
                own.LiveMeasures=new(){ExactYields=new(){Population=initial?16m:13m},QueuedPopulation=0,InvestedPopulation=0};
                own.Districts=[new(){DistrictGuid=30,TileIndex=12,Row=1,Column=2,DefinitionName=initial?"Exploitation":parent,
                    DistrictType=initial?"Exploitation":"Extension",ExtractResource=false,InactiveFlags="None"}];
                frame.Map.HexTilesIncluded=true;
                frame.Map.ExploredHexTiles=[new(){TileIndex=12,Column=2,Row=1,TerritoryIndex=4,
                    VisibilityState="LiveVisible",VisibleDistrictGuid=initial?null:30UL,DistrictName=initial?"":parent}];
                frame.Map.ExploredTerritories=[new(){TerritoryIndex=4,OwnerEmpireIndex=0,SettlementGuid=776,SettlementCenterTileIndex=11}];
            }
            string asset=$"Own cityId=776 F4275 -> F4278 | Project district (2,1) {parent} districtId=30 | "+
                "Completed participation constructionId=182 | Queue 2 -> 1 next=156 | Observed population 16 -> 13.";
            Assert(Done() && Read().Feedback.Contains(asset),"Missing population conversion.");
            const string rates="City rates cityId=776 F4275 -> F4278 | Food net/t 8.837 -> 26.209 | Industry/t 105 -> 95 | Stability target (%) 77 -> 99.";
            bool NoRates()=>!Read().Feedback.Contains("City rates");
            Assert(NoRates(),"Incomplete economy.");
            var later=z.Settlements[0];
            city.LiveMeasures.Growth=new(){Net=8.837m};later.LiveMeasures.Growth=new(){Net=26.209m};
            city.LiveMeasures.ExactYields.Industry=105m;later.LiveMeasures.ExactYields.Industry=95m;
            city.LiveMeasures.ExactYields.StabilityTarget=77m;later.LiveMeasures.ExactYields.StabilityTarget=99m;
            Assert(Read().Feedback.Contains(asset+"\n"+rates),"Own project economics.");
            later.LiveMeasures.Growth.Net=-0.006m;
            Assert(Read().Feedback.Contains("Food net/t 8.837 -> -0.006"),"Negative net.");
            later.LiveMeasures.Growth.Net=0m;
            Assert(Read().Feedback.Contains("Food net/t 8.837 -> 0 |"),"Real zero.");
            later.LiveMeasures.Growth.Net=null;Assert(NoRates(),"Missing net.");
            later.LiveMeasures.Growth.Net=26.209m;
            later.LiveMeasures.ExactYields.Industry=95.0004m;Assert(NoRates(),"Unrepresentable exact industry.");
            later.LiveMeasures.ExactYields.Industry=95m;
            later.LiveMeasures.ExactYields.StabilityTarget=null;Assert(NoRates(),"No stability target.");
            later.LiveMeasures.ExactYields.StabilityTarget=99m;
            z.Meta.SeatObservationSequence=3;Assert(NoRates(),"Repeated observation.");z.Meta.SeatObservationSequence=4;
            var stamp=z.Meta.CapturedAtUtc;z.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc;Assert(NoRates(),"Ambiguous time.");z.Meta.CapturedAtUtc=stamp;
            Assert(Read().Feedback.Contains(rates),"Restored readings.");
            bool Hidden()=>Done() && !Read().Feedback.Contains("Project district");
            z.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";Assert(Hidden(),"Hidden placement.");
            z.Map.ExploredHexTiles[0].VisibilityState="LiveVisible";
            city.Districts[0].DistrictGuid=3;Assert(Hidden(),"District changed identity.");city.Districts[0].DistrictGuid=30;
            city.LiveMeasures.ExactYields.Population=17;Assert(Hidden(),"Inconsistent population.");
            city.LiveMeasures.ExactYields.Population=16;
            city.ConstructionQueue[1].ConstructionId=157;Assert(Hidden(),"Unrelated queue change.");
            city.ConstructionQueue[1].ConstructionId=156;
            project.TileIndex=3;Assert(Hidden(),"Wrong project tile.");project.TileIndex=12;
            Assert(Read().Feedback.Contains(asset),"Lost evidence after restoring fields.");
        });

        const string item="LandUnit_Era6_Common_MainBattleTanks";
        const string native="OrderBuyoutAvailableConstruction";
        static EmpireCompleteHumanView Frame(int tick=22)
        {
            var v=FieldView(1);
            v.Meta.Turn=356;v.Meta.SandboxFrame=tick;
            v.Economy.MoneyStock=28220.874f;
            v.Settlements=[new(){SettlementGuid=903,Status="City",
                ConstructionQueue=[new(){ConstructionId=3810,QueueIndex=0,DefinitionName="Infrastructure_Military_Family06_02",TargetTileIndex=-1}],
                AvailableConstructions=[new(){DefinitionName=item,Category="Unit",IsPositionable=false,IsAvailable=true,
                    BuyoutWithMoneyCost=11891,BuyoutMoneyExact=11891,PopulationInstantExact=3,MoneyInstantExact=0}]}];
            return v;
        }
        static GameActionCommandDto Buy(EmpireCompleteHumanView view)=>
            SimulationOrderToolHandler.TranslateToBridgeCommand("city-purchase","city_buyout",new(){
                ["cityId"]="903",["available"]="true",["mode"]="money",["item"]=item},view).Cmd!;
        static OrderOutcomeKind Result(EmpireCompleteHumanView v,EmpireCompleteHumanView z,
            GameActionCommandDto cmd,GameActionResultDto ticket) =>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,v,z).Outcome;

        Run("SR37 cash unit purchase reports a new formation only when both charges and the visible roster bind",()=>{
            var v=Frame();var z=Frame(23);var cmd=Buy(v);
            var receipt=NativeBuyoutTicket17(v,cmd,765,item,null,native);
            receipt.PostOrderResponseValue=1;
            var pay=receipt.ObservedBuyout!;pay.MoneyPaidExact=11891;pay.InfluencePaidExact=0;
            pay.CompletionPopulationInvestedExact=3;
            foreach(var view in new[]{v,z}){
                bool old=ReferenceEquals(view,v);var meta=view.Meta;meta.BridgeVersion="0.6.20";
                meta.IsAlive=true;meta.WorldSeed=null;meta.WorldWidth=10;meta.WorldHeight=5;
                meta.CapturedAtUtc=DateTimeOffset.Parse(old?"2026-12-01T12:00:00Z":"2026-12-01T12:00:01Z");
                meta.SeatObservationSequence=old?11:12;var c=view.Settlements.Single();
                c.ObservedConstructionQueueLength=1;c.TileIndex=12;c.Column=2;c.Row=1;c.Population=old?12:9;c.QueuedPopulation=0;
                c.LiveMeasures=new(){ExactYields=new(){Population=old?12:9},QueuedPopulation=0,InvestedPopulation=0};
                var e=view.Economy;e.FixedPointScale=1000;
                e.MoneyStockRaw=old?12000000:109000;e.MoneyStockExact=old?12000:109;e.MoneyStock=old?12000:109;
                e.InfluenceStockRaw=30000;e.InfluenceStockExact=30;e.InfluenceStock=30;
                view.Map.HexTilesIncluded=true;
                view.Map.ExploredHexTiles=[new(){VisibilityState="LiveVisible",Column=2,Row=1,TileIndex=12,VisibleArmyGuid=old?0UL:85UL}];
                view.Military.OwnArmies=[];
            }
            z.Military.OwnArmies.Add(new(){ArmyGuid=85,TileIndex=12,Column=2,Row=1,OwnerEmpireIndex=1,UnitsTotalCount=1,
                OwnCondition=new(){HasGoToAction=false,OwnRosterVerified=true,IsLockedByBattle=false},
                Units=[new(){UnitGuid=84,DefinitionName=item,MovementRatioExact=0m,MovementRatio=0}]});
            string Show()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,receipt,v,z).Feedback;
            bool Missing()=>!Show().Contains("New own formation");
            Assert(Show().Contains($"New own formation armyId=85 at (2,1) | unitId=84 {item} | Movement ratio 0 | Observed population 12 -> 9."),"New unit.");
            // A separate direct purchase must not consume the queued copy of the same unit.
            var firstCity=v.Settlements.Single();var lastCity=z.Settlements.Single();
            var queuedBefore29=firstCity.ConstructionQueue.Single();var queuedAfter29=lastCity.ConstructionQueue.Single();
            var queuedCategory29=queuedBefore29.Category;var queuedDef29=queuedBefore29.DefinitionName;
            foreach(var c in new[]{firstCity,lastCity}){
                c.LiveMeasures!.QueuedPopulation=3;c.QueuedPopulation=3;
                c.ConstructionQueue.Single().DefinitionName=item;
                c.ConstructionQueue.Single().Category="Unit";
            }
            Assert(Show().Contains("Queue reserved 3 at both observations. Unreserved population 9 -> 6."),"Separate existing queue population.");
            lastCity.QueuedPopulation=2;Assert(Missing(),"Reservation mismatch.");lastCity.QueuedPopulation=3;
            queuedAfter29.ConstructionId=765;Assert(Missing(),"Unexpected queue purchase.");queuedAfter29.ConstructionId=queuedBefore29.ConstructionId;
            lastCity.LiveMeasures!.InvestedPopulation=1;Assert(Missing(),"Invested population changed.");
            lastCity.LiveMeasures.InvestedPopulation=0;
            foreach(var c in new[]{firstCity,lastCity}){
                c.LiveMeasures!.QueuedPopulation=0;c.QueuedPopulation=0;
                c.ConstructionQueue.Single().DefinitionName=queuedDef29;
                c.ConstructionQueue.Single().Category=queuedCategory29;
            }
            // The same published frame can be observed again after the
            // player roster catches up with settlement payment.
            var fresh=z;var held=System.Text.Json.JsonSerializer.Deserialize<EmpireCompleteHumanView>(
                System.Text.Json.JsonSerializer.Serialize(z))!;
            held.Military.OwnArmies.Clear();held.Map.ExploredHexTiles.Single().VisibleArmyGuid=0;
            z.Meta.SeatObservationSequence=13;z.Meta.CapturedAtUtc=z.Meta.CapturedAtUtc.AddMilliseconds(1600);
            int reads=0;
            EmpireCompleteHumanView Recheck(EmpireCompleteHumanView from,EmpireCompleteHumanView to,bool blocked=false)=>
                SimulationOrderToolHandler.RefreshRecruitmentOnce(cmd,receipt,v,from,
                    (a,ct)=>{reads++;Assert(ReferenceEquals(a,from),"stale input");return Task.FromResult(to);},
                    ()=>blocked,CancellationToken.None).GetAwaiter().GetResult();
            Assert(ReferenceEquals(Recheck(held,fresh,true),held) && reads==0,"closed input");
            Assert(ReferenceEquals(Recheck(fresh,held),fresh) && reads==0,"synchronized roster");
            Assert(ReferenceEquals(Recheck(held,held),held) && reads==1,"only one refresh");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,receipt,v,held).Feedback
                .Contains("not yet confirmed in the visible roster"),"unconfirmed unit not identified");
            Assert(ReferenceEquals(Recheck(held,fresh),fresh) && reads==2,"same frame later observation");
            fresh.Meta.LoadId="different";
            Assert(ReferenceEquals(Recheck(held,fresh),held) && reads==3,"foreign load used");
            fresh.Meta.LoadId=held.Meta.LoadId;
            fresh.Meta.SeatObservationSequence=held.Meta.SeatObservationSequence;
            Assert(ReferenceEquals(Recheck(held,fresh),held) && reads==4,"duplicate observation used");
            fresh.Meta.SeatObservationSequence=13;
            receipt.PostOrderResponseValue=0;
            Assert(ReferenceEquals(Recheck(held,fresh),held) && reads==4,"failed charge reread");
            receipt.PostOrderResponseValue=1;
            var arm=z.Military.OwnArmies.Single();
            var anchor=System.Text.Json.JsonSerializer.Deserialize<ArmyCompleteState>(System.Text.Json.JsonSerializer.Serialize(arm))!;
            anchor.Units.Single().UnitGuid=83;v.Military.OwnArmies.Add(anchor);
            v.Map.ExploredHexTiles.Single().VisibleArmyGuid=85;
            var member=System.Text.Json.JsonSerializer.Deserialize<ArmyCompleteState>(System.Text.Json.JsonSerializer.Serialize(anchor))!.Units.Single();
            arm.Units.Add(member);arm.UnitsTotalCount=2;
            bool Added()=>Show().Contains("Added to existing own formation armyId=85 at (2,1) | unitId=84 "+item+" | Movement ratio 0 | Observed population 12 -> 9.");
            Assert(Added() && Missing(),"member added to a standing formation");
            Assert(ReferenceEquals(Recheck(fresh,held),fresh) && reads==4,"complete reinforcement reread");
            member.DefinitionName="other";Assert(!Added(),"member substituted");member.DefinitionName=item;
            member.UnitGuid=77;Assert(!Added(),"member replaced");member.UnitGuid=83;
            anchor.OwnCondition!.HasGoToAction=true;Assert(!Added(),"in transit");anchor.OwnCondition.HasGoToAction=false;
            anchor.OwnCondition.IsLockedByBattle=true;Assert(!Added(),"in battle");anchor.OwnCondition.IsLockedByBattle=false;
            v.Map.ExploredHexTiles.Single().VisibleArmyGuid=0;Assert(!Added(),"wrong previous location");
            v.Military.OwnArmies.Clear();arm.Units.Remove(member);arm.UnitsTotalCount=1;
            z.Meta.SeatObservationSequence=12;z.Meta.CapturedAtUtc=held.Meta.CapturedAtUtc;
            Assert(!Missing(),"roster fixture restored");
            var u=z.Military.OwnArmies.Single().Units.Single();
            u.UnitGuid=null;Assert(Missing(),"Missing unit ID.");
            u.UnitGuid=0;Assert(Missing(),"Unit ID.");u.UnitGuid=84;
            u.DefinitionName="Different";Assert(Missing(),"Wrong unit.");u.DefinitionName=item;
            pay.CompletionPopulationInvestedExact=2;Assert(Missing(),"Completion charge.");pay.CompletionPopulationInvestedExact=3;
            pay.MoneyPaidExact=11890;Assert(Missing(),"Direct charge.");pay.MoneyPaidExact=11891;
            z.Map.ExploredHexTiles[0].VisibleArmyGuid=0;Assert(Missing(),"Missing location.");
            z.Map.ExploredHexTiles[0].VisibleArmyGuid=85;
            Assert(!Missing(),"Unstable repeated observation.");
        });
        Run("CityOrders11: T24 population investment in a participation requires the original project event",()=>
        {
            const string parent="Extension_ArtificialWonder_Era1_TempleOfArtemis";
            const string child="Extension_ArtificialWonderParticipation_Era1_TempleOfArtemis";
            const string order="OrderBuyoutConstructionWithPopulationAt";
            var v=FieldView(0);var z=FieldView(0);
            foreach(var frame in new[]{v,z})
            {
                frame.Meta.BridgeVersion="0.6.19";frame.Meta.Turn=24;
                frame.Settlements=[new(){SettlementGuid=776,Status="City",Population=13,
                    ObservedConstructionQueueLength=1,ConstructionQueue=[new(){QueueIndex=0,ConstructionId=156,
                        DefinitionName="Other",TargetTileIndex=-1}]}];
            }
            v.Meta.SandboxFrame=4275;z.Meta.SandboxFrame=4278;
            var city=v.Settlements[0];city.Population=16;city.ObservedConstructionQueueLength=2;
            city.ConstructionQueue[0].QueueIndex=1;
            city.ConstructionQueue.Insert(0,new(){QueueIndex=0,ConstructionId=182,DefinitionName=child,
                TargetTileIndex=-1,Category="EmpireWideConstructionParticipation",BuyoutPopulationExact=3m,
                Presentation=new(){PopulationButtonVisible=true,PopulationAllowed=true,PopulationAffordable=true}});
            var project=new EmpireWideConstructionDto{DefinitionName=parent,ParticipationDefinitionName=child,
                ParticipantsObserved=true,ParticipatingSettlementGuids=[776],EmpireIndex=0,VisibleSiteOnly=false,
                IsAllocated=true,Status="InConstruction",InvestedExact=133.9m,CostExact=245m,TileIndex=1925};
            v.WondersAndProjects.EmpireWideConstructions=[project];
            var cmd=new GameActionCommandDto{ActionType="buyout_construction",ActionId="buy",Parameters=new(){
                ["constructionId"]="182",["constructionIndex"]="0",["settlementGuid"]="776",["currency"]="Population"}};
            var live=new GameActionResultDto{ActionType=cmd.ActionType,ActionId=cmd.ActionId,OrderType=order,
                Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid"};
            var req=new GameActionBatchRequest{ExpectedTurn=24,Commands=[cmd]};
            var reply=new GameActionBatchResponse{Turn=24,EmpireIndex=0,TotalCommands=1,SucceededCount=1,Results=[live]};
            (OrderOutcomeKind Outcome,string Feedback) Read()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,live,v,z);
            bool Done()=>Read().Outcome==OrderOutcomeKind.Applied;
            Assert(Read().Outcome==OrderOutcomeKind.PendingOrUnverified,
                "The population drop and a vanished queue row were accepted without the native event.");
            var proof=new OwnBuyoutCompletionDto{ActionId=cmd.ActionId,OrderType=order,ViewerEmpireIndex=0,
                Turn=24,SettlementGuid=776,ConstructionId=182,DefinitionName=child,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,
                PopulationInvested=3,Project=new(){DefinitionName=parent,BuyOutType="Population",Status="Finished",
                    FailureFlags="None",PopulationBoughtOutPaidExact=3m}};
            var bytes=JsonSerializer.Serialize(proof);
            live.ObservedBuyout=JsonSerializer.Deserialize<OwnBuyoutCompletionDto>(bytes)!;
            Assert(PlayerViewBoundary.Matches(0,req,reply) && Done() && Read().Feedback.Contains("Native payment 3 Population") &&
                Read().Feedback.Contains(parent) && live.ObservedBuyout.Completed==null && live.ObservedBuyout.HasBeenBoughtOut==null,
                "The native project event was dropped or impersonated a regular completion.");
            using var log=JsonDocument.Parse(JsonSerializer.Serialize(CityOrderObservation.Select(v,cmd,v)));
            var observed=log.RootElement.GetProperty("Project");
            Assert(observed.GetProperty("DefinitionName").GetString()==parent &&
                observed.GetProperty("SelectedCityFunding").GetBoolean(),"Operator audit lost the selected project.");
            foreach(var corrupt in new Action<OwnBuyoutCompletionDto>[]{
                r=>r.Project.Status="BoughtOut",r=>r.Project.FailureFlags="ConstructionInsideBattle",
                r=>r.Project.BuyOutType="Money",r=>r.Project.PopulationBoughtOutPaidExact=2m,
                r=>r.PopulationInvested=null,r=>r.MoneyPaidExact=0m,r=>r.ViewerEmpireIndex=1,
                r=>r.HasBeenBoughtOut=true,r=>r.Completed=true,r=>r.TileIndex=0,r=>r.OrderCurrencyType="Population",
                r=>r.ConstructionId=91,r=>r.SettlementGuid=902,r=>r.ActionId="another"})
            {
                var altered=JsonSerializer.Deserialize<OwnBuyoutCompletionDto>(bytes)!;
                corrupt(altered);live.ObservedBuyout=altered;
                Assert(!PlayerViewBoundary.Matches(0,req,reply) && !Done(),"A mixed event, payment or owner passed.");
            }
            live.ObservedBuyout=proof;
            project.ParticipatingSettlementGuids.Clear();Assert(!Done(),"Missing membership.");
            project.ParticipatingSettlementGuids.Add(776);
            proof.Project.DefinitionName="Different";Assert(!Done(),"Wrong parent.");
            proof.Project.DefinitionName=parent;
            project.EmpireIndex=1;Assert(!Done(),"Foreign project.");project.EmpireIndex=0;
            project.VisibleSiteOnly=true;Assert(!Done(),"Site-only project.");project.VisibleSiteOnly=false;
            z.WondersAndProjects.EmpireWideConstructions=[project];
            Assert(!Done(),"The selected parent is still active.");
            var retained=new EmpireWideConstructionDto{DefinitionName=parent,ParticipationDefinitionName=child,
                IsAllocated=true,Status="Finished",VisibleSiteOnly=false,EmpireIndex=0,TileIndex=project.TileIndex};
            z.WondersAndProjects.EmpireWideConstructions=[retained];Assert(Done(),"Retained project dropped.");
            retained.DefinitionName="Other";Assert(!Done(),"Two incompatible parents reconciled.");
            retained.DefinitionName=parent;retained.ParticipationDefinitionName="Other";Assert(!Done(),"Child changed.");
            retained.ParticipationDefinitionName=child;retained.TileIndex++;Assert(!Done(),"Site changed.");
            retained.TileIndex=project.TileIndex;z.WondersAndProjects.EmpireWideConstructions.Add(retained);
            Assert(!Done(),"Two retained rows accepted.");
            z.WondersAndProjects.EmpireWideConstructions.Clear();
            project.ParticipatingSettlementGuids=[776,910,910];Assert(!Done(),"Duplicate participation.");
            project.ParticipatingSettlementGuids=[776,0];Assert(!Done(),"Invalid member.");
            project.ParticipatingSettlementGuids=[776];
            var tail=z.Settlements[0].ConstructionQueue;
            z.Settlements[0].ConstructionQueue=null!;z.Settlements[0].ObservedConstructionQueueLength=null;
            Assert(!Done(),"Unobserved queue treated as absent.");
            z.Settlements[0].ConstructionQueue=tail;z.Settlements[0].ObservedConstructionQueueLength=1;
            tail[0].QueueIndex=2;Assert(!Done(),"Sparse queue treated as evidence.");tail[0].QueueIndex=0;
            Assert(Done(),"Coherent event was incorrectly rejected.");
            z.Settlements[0].ObservedConstructionQueueLength=null;
            Assert(!Done(),"Incomplete final queue.");
            z.Settlements[0].ObservedConstructionQueueLength=1;
            z.Settlements[0].ConstructionQueue[0].ConstructionId=182;Assert(!Done(),"Same row remains.");
            z.Settlements[0].ConstructionQueue[0].ConstructionId=156;
            z.Meta.SandboxFrame=v.Meta.SandboxFrame;Assert(!Done(),"Stale frame.");
            z.Meta.SandboxFrame++;
            proof.LoadId="another";Assert(!Done(),"Another load.");
        });
        Run("BuyoutReceipt17. A T356 direct unit completion is verified without an infrastructure, unit lookup or inferred price",()=>
        {
            var v=Frame();var z=Frame(23);var cmd=Buy(v);
            var receipt=NativeBuyoutTicket17(v,cmd,9007199254740993UL,item,null,native);
            var wire=JsonSerializer.Deserialize<GameActionResultDto>(JsonSerializer.Serialize(receipt))!;
            Assert(cmd.ActionType=="buyout_available_construction" && !cmd.Parameters.ContainsKey("tileIndex") &&
                wire.ObservedBuyout?.ConstructionId==9007199254740993UL &&
                Result(v,z,cmd,wire)==OrderOutcomeKind.Applied,"Native completion missing.");
            wire.ObservedBuyout=null;
            z.Economy.MoneyStock-=11891;
            z.Settlements[0].BuiltInfrastructures.Add(new(){DefinitionName=item});
            Assert(Result(v,z,cmd,wire)==OrderOutcomeKind.PendingOrUnverified,"A currency change or building proved a unit purchase.");
        });
        Run("Native payment records are independent from menu prices, terminal balances and completion",()=>
        {
            var before=Frame();var after=Frame(23);var cmd=Buy(before);
            var result=NativeBuyoutTicket17(before,cmd,71,item,null,native);
            var receipt=result.ObservedBuyout!;
            var req=new GameActionBatchRequest{ExpectedTurn=356,Commands=[cmd]};
            var reply=new GameActionBatchResponse{Turn=356,EmpireIndex=1,TotalCommands=1,SucceededCount=1,Results=[result]};
            string Text()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,result,before,after).Feedback;
            Assert(!Text().Contains("Native payment"),"The catalog quote was treated as a payment.");
            receipt.MoneyPaidExact=84.375m;receipt.InfluencePaidExact=0m;
            var wire=JsonSerializer.Deserialize<GameActionResultDto>(JsonSerializer.Serialize(result))!;
            Assert(wire.ObservedBuyout?.MoneyPaidExact==84.375m && wire.ObservedBuyout.InfluencePaidExact==0m &&
                wire.ObservedBuyout.PopulationInvested==null && PlayerViewBoundary.Matches(1,req,reply) &&
                Text().Contains("84.375 Money, 0 Influence") && !Text().Contains("11891"),
                "A payment mixed an instant charge with the later ledger, or zero was lost.");
            foreach (Action corrupt in new Action[]{()=>receipt.InfluencePaidExact=null,()=>receipt.MoneyPaidExact=-1m,
                ()=>receipt.PopulationInvested=0,()=>receipt.OrderCurrencyType="Influence",()=>receipt.HasBeenBuyWith="Population"})
            {
                corrupt();
                Assert(!PlayerViewBoundary.Matches(1,req,reply) &&
                    Result(before,after,cmd,result)==OrderOutcomeKind.PendingOrUnverified,
                    "A partial, contradictory or misattributed payment was published.");
                receipt.InfluencePaidExact=0m;receipt.MoneyPaidExact=84.375m;receipt.PopulationInvested=null;
                receipt.OrderCurrencyType=receipt.HasBeenBuyWith="Money";
            }
            cmd.Parameters["currency"]="Influence";receipt.OrderCurrencyType=receipt.HasBeenBuyWith="Influence";
            receipt.MoneyPaidExact=2.25m;receipt.InfluencePaidExact=354.333m;
            Assert(PlayerViewBoundary.Matches(1,req,reply) && Text().Contains("2.25 Money, 354.333 Influence"),
                "The two actual direct charges were conflated.");
        });
        Run("A transfer requires matching native balance readings and the exact payment branch",()=>
        {
            Assert(BuyoutPaymentGuard.Settled(1000000.006m,1000000.003m,.003m) &&
                BuyoutPaymentGuard.Settled(-10m,-10m,0m) && !BuyoutPaymentGuard.Settled(-10m,-10m,.001m) &&
                !BuyoutPaymentGuard.Settled(5m,null,5m) && !BuyoutPaymentGuard.Settled(5m,6m,-1m) &&
                !BuyoutPaymentGuard.Settled(decimal.MaxValue,decimal.MinValue,1m),
                "A rounded, missing or skipped payment was accepted.");
            Assert(BuyoutPaymentGuard.Matches("OrderBuyoutConstructionAt","Money",5m,null,null) &&
                !BuyoutPaymentGuard.Matches("OrderBuyoutConstructionAt","Money",5m,0m,null) &&
                BuyoutPaymentGuard.Matches("OrderBuyoutConstructionAt","Influence",null,0m,null) &&
                BuyoutPaymentGuard.Matches("OrderBuyoutAvailableConstructionWithPopulation","Population",null,null,4) &&
                !BuyoutPaymentGuard.Matches("OrderBuyoutConstructionWithPopulationAt","Population",null,null,-1) &&
                !BuyoutPaymentGuard.Matches("OrderBuyoutConstructionWithPopulationAt","Money",null,null,1),
                "Direct, queued and population-only fees cannot share an untyped amount.");
        });

        Run("BuyoutReceipt17. Wrong selection, epoch, seat, order, definition, currency and flags stay unconfirmed",()=>
        {
            var v=Frame();var z=Frame(23);var cmd=Buy(v);
            foreach(Action<OwnBuyoutCompletionDto> mismatch in new Action<OwnBuyoutCompletionDto>[]{
                r=>r.ViewerEmpireIndex=2,r=>r.GameId="other",r=>r.LoadId="other",r=>r.Turn++,
                r=>r.ActionId="other",r=>r.OrderType="other",r=>r.SettlementGuid=904,
                r=>r.ConstructionId=0,r=>r.ConstructionId=3810,r=>r.DefinitionName="another",
                r=>r.TileIndex=0,r=>r.HasBeenBuyWith="Influence",r=>r.OrderCurrencyType=null,
                r=>r.Completed=null,r=>r.Completed=false,r=>r.HasBeenBoughtOut=false,
                r=>r.FailureFlags="ConstructionInsideBattle",r=>r.FailureFlags=null!})
            {
                var ticket=NativeBuyoutTicket17(v,cmd,71,item,null,native);
                mismatch(ticket.ObservedBuyout);
                Assert(Result(v,z,cmd,ticket)==OrderOutcomeKind.PendingOrUnverified,"Contradictory proof was accepted.");
            }
        });
        Run("BuyoutReceipt17. An unbound response is never published to another seat or sale",()=>
        {
            var v=Frame();var cmd=Buy(v);var proof=NativeBuyoutTicket17(v,cmd,71,item,null,native);
            var req=new GameActionBatchRequest{ExpectedTurn=356,Commands=[cmd]};
            var reply=new GameActionBatchResponse{Turn=356,EmpireIndex=1,TotalCommands=1,SucceededCount=1,Results=[proof]};
            bool Safe()=>PlayerViewBoundary.Matches(1,req,reply);
            Assert(Safe(),"Matching order rejected.");
            proof.ObservedBuyout.ViewerEmpireIndex=3;
            Assert(!Safe(),"Foreign event accepted.");
            proof.ObservedBuyout.ViewerEmpireIndex=1;proof.ObservedBuyout.SettlementGuid=949;
            Assert(!Safe(),"Different city accepted.");
            proof.ObservedBuyout.SettlementGuid=903;proof.ObservedBuyout.ActionId="other";
            Assert(!Safe(),"Cross-order completion accepted.");
        });
        Run("BuyoutReceipt17. Native completion cannot rescue a timeout, rejected ticket or rolled-over turn",()=>
        {
            var v=Frame();var z=Frame(23);var cmd=Buy(v);
            foreach(Action<GameActionResultDto> change in new Action<GameActionResultDto>[]{
                t=>t.IsTimeout=true,t=>t.Succeeded=false,t=>t.PostOrderResponse="Rejected",t=>t.OrderResponse="Timeout",
                t=>t.OrderType="OrderBuyoutConstructionByGuid",t=>t.ActionType="another",t=>t.ActionId="another"})
            {
                var ticket=NativeBuyoutTicket17(v,cmd,71,item,null,native);
                change(ticket);Assert(Result(v,z,cmd,ticket)!=OrderOutcomeKind.Applied,"Ticket binding ignored.");
            }
            z.Meta.Turn++;
            Assert(Result(v,z,cmd,NativeBuyoutTicket17(v,cmd,71,item,null,native))!=OrderOutcomeKind.Applied,
                "A subsequent turn was presented as immediate confirmation.");
        });
        Run("BuyoutReceipt17. Population has its own order type and no order-currency field",()=>
        {
            var v=Frame();var z=Frame(23);var cmd=Buy(v);
            cmd.Parameters["currency"]="Population";
            var ticket=NativeBuyoutTicket17(v,cmd,71,item,null,"OrderBuyoutAvailableConstructionWithPopulation");
            Assert(Result(v,z,cmd,ticket)==OrderOutcomeKind.Applied,"Population proof rejected.");
            ticket.ObservedBuyout.OrderCurrencyType="Population";
            Assert(Result(v,z,cmd,ticket)==OrderOutcomeKind.PendingOrUnverified,"Invented order currency accepted.");
        });
        Run("BuyoutReceipt17. A queue event must identify the selected GUID and its definition and site",()=>
        {
            var v=Frame();var z=Frame(23);var q=v.Settlements[0].ConstructionQueue[0];
            var cmd=new GameActionCommandDto{ActionId="queue",ActionType="buyout_construction",Parameters=new(){
                ["settlementGuid"]="903",["currency"]="Money",["constructionId"]="3810",["constructionIndex"]="0"}};
            var ticket=NativeBuyoutTicket17(v,cmd,3810,q.DefinitionName,null,"OrderBuyoutConstructionAt");
            Assert(Result(v,z,cmd,ticket)==OrderOutcomeKind.PendingOrUnverified,"Still-queued row marked removed.");
            z.Settlements[0].ConstructionQueue.Clear();
            Assert(Result(v,z,cmd,ticket)==OrderOutcomeKind.Applied,"Verified current construction receipt was lost.");
            Assert(Result(v,z,cmd,NativeBuyoutTicket17(v,cmd,3810,q.DefinitionName,null,"OrderBuyoutConstructionByGuid"))==
                OrderOutcomeKind.PendingOrUnverified,"A non-player order confirmed a current purchase.");
            cmd.Parameters["currency"]="Population";
            Assert(Result(v,z,cmd,NativeBuyoutTicket17(v,cmd,3810,q.DefinitionName,null,"OrderBuyoutConstructionWithPopulationAt"))==
                OrderOutcomeKind.Applied,"Current population buyout lost.");
            cmd.Parameters["currency"]="Money";
            ticket.ObservedBuyout.ConstructionId=3811;
            Assert(Result(v,z,cmd,ticket)==OrderOutcomeKind.PendingOrUnverified,"Different GUID accepted.");
            ticket.ObservedBuyout.ConstructionId=3810;ticket.ObservedBuyout.TileIndex=17;
            Assert(Result(v,z,cmd,ticket)==OrderOutcomeKind.PendingOrUnverified,"Different site accepted.");
            ticket.ObservedBuyout=null;
            Assert(Result(v,z,cmd,ticket)==OrderOutcomeKind.PendingOrUnverified,"Disappearance alone authenticated the purchase.");
        });
    }
}
