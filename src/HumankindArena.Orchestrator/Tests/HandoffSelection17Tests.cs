using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunHandoffSelection17Tests(Action<string,Action> Run)
    {
        Run("Handoff needs the actual seat count and explicit commitments before loading",()=>
        {
            var missing=new ScenarioPlan {SourceTitle="opening",SourceTurn=90,TargetTurn=91};
            try { missing.Validate();throw new Exception("Opening silently acquired four seats."); }
            catch (InvalidDataException) {}
            var era=new PreparationOrder{Seat=0,Turn=90,Tool="advance_era",Args=new(){{"culture","selected"}}};
            Assert(!era.IsValid(4),"A missing defer became confirmation.");
            era.Args["defer"]="false";
            Assert(era.IsValid(4),"An explicit culture commitment was lost.");
            era.Args["transcend"]="true";
            Assert(!era.IsValid(4),"Two choices were provided.");
            var move=new PreparationOrder{Seat=0,Tool="move_army",Args=new(){{"armyId","1"},{"x","0"},{"y","1"}}};
            Assert(!move.IsValid(4,90),"Travel horizon missing.");
            move.Args["maxTurns"]="31";
            Assert(move.IsValid(4,90),"Explicit 31-turn horizon was clamped.");
            var row=new PreparationOrder{Seat=0,Tool="develop_deposit",Args=new(){{"x","0"},{"y","1"}}};
            Assert(!row.IsValid(4,90),"Unknown operation picked an investment.");
            row.Args["op"]="invest";
            Assert(row.IsValid(4,90),"Investment lost.");
            row.Args["op"]="buyout";
            Assert(!row.IsValid(4,90),"Missing city, item and currency.");
            row.Args["cityId"]="1";row.Args["item"]="current";row.Args["currency"]="Money";
            Assert(row.IsValid(4,90),"Explicit purchase lost.");
            row.Args["currency"]="Gold";
            Assert(!row.IsValid(4,90),"Bad currency.");
        });

        Run("T92 interim Idle is not arrival and does not authorize another order",()=>
        {
            var first=FieldView();
            var passing=FieldView();
            var arrived=FieldView();
            passing.Meta.SandboxFrame=first.Meta.SandboxFrame+1;
            arrived.Meta.SandboxFrame=passing.Meta.SandboxFrame+3;
            var b=FieldOperationRules.Army(passing,33);
            b.TileIndex=1;b.State="Idle";b.GoToDestinationTileIndex=2;b.GoToDestinationTurn=null;
            var z=FieldOperationRules.Army(arrived,33);
            z.TileIndex=2;z.GoToDestinationTileIndex=null;
            int count=0;
            Task<EmpireCompleteHumanView?> Read(CancellationToken token)
            {
                count++;
                return Task.FromResult<EmpireCompleteHumanView?>(arrived);
            }
            bool Check()=>PreparationOrder.ObserveArrivalAsync(first,passing,33,2,Read,default).GetAwaiter().GetResult();
            Assert(Check() && count==1,"An outstanding route must be observed until it reaches the chosen tile.");
            arrived.Meta.LoadId="other";
            Assert(!Check() && count==2,"A different loading instance could not confirm movement.");
            b.GoToDestinationTileIndex=0;
            Assert(!Check() && count==2,"A changed destination must not be waited on.");
        });

        Run("T356 handoff observes a roster gap during movement and never follows a changed formation",()=>
        {
            var start=FieldView();var moving=FieldView();var gap=FieldView();var finish=FieldView();
            moving.Meta.SandboxFrame++;gap.Meta.SandboxFrame+=2;finish.Meta.SandboxFrame+=3;
            var selected=FieldOperationRules.Army(moving,33);
            selected.TileIndex=1;selected.GoToDestinationTileIndex=2;selected.GoToDestinationTurn=0;
            selected.IsLocked=true;
            gap.Military.OwnArmies.RemoveAll(a=>a.ArmyGuid==33);
            var arrived=FieldOperationRules.Army(finish,33);
            arrived.TileIndex=2;arrived.GoToDestinationTileIndex=null;
            bool Test()
            {
                var views=new Queue<EmpireCompleteHumanView>([gap,finish]);
                return PreparationOrder.ObserveArrivalAsync(start,moving,33,2,
                    _=>Task.FromResult<EmpireCompleteHumanView?>(views.Dequeue()),default).GetAwaiter().GetResult();
            }
            Assert(Test(),"A moving formation was dropped at an intermediate snapshot.");
            arrived.Units[0].UnitGuid=110044;
            Assert(!Test(),"A different roster inherited an earlier travel receipt.");
            arrived.Units[0].UnitGuid=31;gap.Meta.LoadId="new";
            Assert(!Test(),"A load boundary disappeared inside a gap.");
        });

        Run("T92 own siege can be verified from its visible district without a city identifier",()=>
        {
            var a=FieldView();var b=FieldView();
            foreach(var v in new[]{a,b})
            {
                v.Meta.BridgeVersion="0.6.17"; v.Map.HexTilesIncluded=true;
                var h=v.Map.ExploredHexTiles.Single(x=>x.TileIndex==1);
                h.TerritoryIndex=7;h.DistrictName="site";h.VisibilityState="LiveVisible";
                v.Map.ExploredTerritories=[new(){TerritoryIndex=7,OwnerEmpireIndex=2}];
            }
            b.Meta.SandboxFrame=a.Meta.SandboxFrame+1;
            var siege=new SiegeSummaryDto{BattleGuid=13,SiegeGuid=17,ViewerRole="Besieger",BesiegerEmpireIndex=1,
                BesiegerArmyGuid=33,DefenderEmpireIndex=2,SiegeState="WaitTurn",TileIndex=-1,IsVisibleToViewer=true};
            b.Military.ActiveSieges=[siege];
            var fight=new BattleCompleteState{BattleGuid=13,BattleState="Siege",IsAmbush=false,
                AttackerEmpireIndex=1,AttackerMainArmyGuid=33,DefenderEmpireIndex=2,
                ViewerTurn=new(){BattleState="Siege",EmpireIndex=1,OwnContenderVerified=true,ViewerRole="Attacker"},
                Report=new(){Available=true,SimulationBattleState="Siege",AttackerTileIndex=0,DefenderTileIndex=1}};
            b.Military.ActiveBattles=[fight];
            var cmd=new GameActionCommandDto{ActionId="site",ActionType="create_battle",
                Parameters=new(){{"attackerArmyGuid","33"},{"targetGuid","555"},{"tileIndex","1"},{"useInstantResolve","false"}}};
            var ticket=new GameActionResultDto{Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",OrderType="OrderCreateBattle",
                ActionId="site",SubmittedTargetTile=1,SubmittedTargetKind="MainBorough"};
            bool Verified()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,a,b).Outcome==OrderOutcomeKind.Applied;
            Assert(Verified() && siege.SettlementGuid==0 && siege.TileIndex==-1,"The visible district was not sufficient.");
            fight.Report.DefenderTileIndex=2;
            Assert(!Verified(),"A different site proved a siege.");
            fight.Report.DefenderTileIndex=1;
            b.Map.ExploredHexTiles.Single(x=>x.TileIndex==1).VisibilityState="ExploredFogged";
            Assert(!Verified(),"The target left sight.");
        });

        Run("Map projection and wire types distinguish missing counters, real zeros and unavailable patrols",()=>
        {
            var empty=new TerritoryCompleteState();
            Assert(empty.NumberOfDistricts==null && empty.HasHarbour==null && empty.Patrolled==null &&
                empty.TotalTileCount==null && empty.Claimed==null && empty.IsCoastal==null,"Masked land has synthetic facts.");
            var observed=new TerritoryCompleteState{NumberOfDistricts=0,Patrolled=false,PatrolledByEmpireBits=0,
                HasHarbour=false,Claimed=false};
            var copy=JsonSerializer.Deserialize<TerritoryCompleteState>(JsonSerializer.Serialize(observed))!;
            Assert(copy.Patrolled==false && copy.HasHarbour==false && copy.PatrolledByEmpireBits==0 && copy.NumberOfDistricts==0,
                "An actual zero or false was not preserved.");
            var q=new QueuePresentationDto();
            Assert(!q.ProductionTurns.HasValue && !q.RemainingProductionTurns.HasValue &&
                new DistrictCompleteState().FortificationLevel==null,"Missing timers or fortification were invented.");
        });

        Run("Opening digests distinguish adjacent native integer amounts beyond Single precision",()=>
        {
            var v=FieldView();
            var d=new DemandDto{MoneyValue=16777216,MoneyValueExact=16777216};
            v.Diplomacy.Demands=[d];
            string Key()=>ScenarioPlan.Fingerprint(new Dictionary<int,EmpireCompleteHumanView>{{1,v}});
            string start=Key();
            d.MoneyValueExact++;
            Assert(Key()!=start,"Rounding combined distinct demand amounts.");
            d.MoneyValueExact--;
            Assert(Key()==start,"The same reading did not reproduce the opening.");
            v.Economy.MoneyNetExact=0;
            string zero=Key();
            v.Economy.MoneyNetExact=0.001m;
            Assert(Key()!=zero,"A single native unit of income was ignored.");
        });
    }
}
