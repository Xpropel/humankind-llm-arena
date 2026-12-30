using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunMigrationChangeTests(Action<string,Action> run)
    {
        const string ability="agrarian_steal_pop";
        EmpireCompleteHumanView State(bool post)
        {
            var v=FieldView(2);var m=v.Meta;
            m.GameId="g";m.LoadId="l";m.EmpireIndex=2;m.Turn=9;m.SandboxFrame=post?84:81;
            m.WorldWidth=76;m.WorldHeight=43;m.BridgeVersion=ArenaRelease.Current;
            m.SeatObservationSequence=post?22:21;v.UnavailableSections.Clear();
            var e=v.Economy;e.FixedPointScale=1000;e.InfluenceStock=post?2.75f:19;e.InfluenceStockExact=post?2.75m:19;
            e.InfluenceStockRaw=post?2750:19000;
            v.EraAndCulture.AffinityOrientation="Farmer";
            v.EraAndCulture.AffinityStatus=new(){["FailureFlags"]="NoCitySelected"};
            v.EraAndCulture.AffinityTargets=new(){ViewerEmpireIndex=2,Turn=9,SandboxFrame=m.SandboxFrame,Ability=ability,
                Targets=[new(){TargetId=736,FailureFlags=post?"ActionNotReady":"None",InfluenceCost=post?20:16.25m,
                    PopulationGain=3,CityOrderValid=!post,CooldownTurns=post?2:null}]};
            v.Settlements=[new(){SettlementGuid=736,TileIndex=2023,MainTerritoryIndex=41,Column=47,Row=26,Status="City",
                Population=post?9:6,GrowthNet=post?-7.1f:12.4f,
                LiveMeasures=new(){ExactYields=new(){Population=post?9:6},Growth=new(){Net=post?-7.1m:12.4m}}}];
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[new(){TileIndex=2023,Column=47,Row=26,TerritoryIndex=41,VisibilityState="LiveVisible"}];
            return v;
        }
        GameActionCommandDto Order()=>new(){ActionId="test",ActionType="use_affinity_ability",
            Parameters=new(){["ability"]=ability,["settlementGuid"]="736"}};
        GameActionResultDto Ticket()=>new(){Succeeded=true,ActionId="test",ActionType="use_affinity_ability",
            OrderType="OrderStealPopulationWithFarmerAffinity",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
        run("SR37 migration binds the old price, population gain and signed food change to the chosen city",()=>{
            var a=State(false);var b=State(true);
            var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,Order(),Ticket(),a,b);
            Assert(result.Outcome==OrderOutcomeKind.Applied && result.Feedback.Contains(
                "Population 6 → 9 | Influence 19 → 2.75 | Net food 12.4 → -7.1/t | Preview +3 Population, cost 16.25 Influence | F81 -> F84 observed net changes. | CooldownRemaining=2t"),result.Feedback);
            b.Settlements[0].GrowthNet=43;
            var incomplete=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,Order(),Ticket(),a,b);
            Assert(incomplete.Outcome==OrderOutcomeKind.Applied && !incomplete.Feedback.Contains("Net food"),"inconsistent growth");
        });
        run("SR37 migration does not accept unrelated population and currency changes",()=>{
            for(int i=0;i<18;i++){
                var a=State(false);var b=State(true);var t=Ticket();var action=Order();
                switch(i){
                    case 0:t.ActionId="another";break;
                    case 1:t.PostOrderResponseValue=null;break;
                    case 2:action.Parameters["settlementGuid"]="735";break;
                    case 3:a.EraAndCulture.AffinityTargets.Targets[0].PopulationGain=4;break;
                    case 4:a.EraAndCulture.AffinityTargets.Targets[0].InfluenceCost=16;break;
                    case 5:b.EraAndCulture.AffinityTargets.Targets[0].CooldownTurns=0;break;
                    case 6:b.EraAndCulture.AffinityTargets.Targets[0].CityOrderValid=true;break;
                    case 7:b.Meta.SeatObservationSequence=21;break;
                    case 8:b.Economy.InfluenceStockRaw=2800;break;
                    case 9:b.Settlements[0].Population=10;break;
                    case 10:b.Settlements[0].TileIndex++;break;
                    case 11:b.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";break;
                    case 12:b.Settlements.Add(b.Settlements[0]);break;
                    case 13:b.Meta.LoadId="l2";break;
                    case 14:a.EraAndCulture.AffinityTargets.Targets[0].CityOrderValid=null;break;
                    case 15:t.FailureCode="refused";break;
                    case 16:a.EraAndCulture.AffinityTargets.Targets[0].CooldownTurns=2;break;
                    case 17:b.Settlements[0].LiveMeasures.ExactYields.Population=7;break;
                }
                var observed=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,action,t,a,b);
                Assert(observed.Outcome!=OrderOutcomeKind.Applied,"unproven migration "+i);
            }
        });
    }
}
