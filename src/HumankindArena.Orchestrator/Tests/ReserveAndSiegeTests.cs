using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunReserveAndSiegeTests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Frame(bool joined){
            var v=new EmpireCompleteHumanView();
            var m=v.Meta;
            m.EmpireIndex=2;m.EmpireGuid=100;m.NumberOfMajorEmpires=4;m.IsAlive=true;
            m.GameId="reserve";m.LoadId="load";m.Turn=13;m.WorldWidth=8;m.WorldHeight=6;
            m.BridgeVersion=ArenaRelease.Current;m.SandboxFrame=joined?5:3;
            m.SeatObservationSequence=joined?5:4;m.ObservationSequence=joined?15:13;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);
            v.Map.HexTilesIncluded=true;
            v.Military.OwnArmies.Add(new(){ArmyGuid=11,OwnerEmpireIndex=2,UnitsTotalCount=1,
                TileIndex=joined?15:23,Column=7,Row=joined?1:2,Units=[new(){UnitGuid=12}],
                State=joined?"Attacking":"Idle",IsLocked=joined,OwnCondition=new(){IsLockedByBattle=joined}});
            var battle=new BattleCompleteState {BattleGuid=31,BattleState="ContenderRound",ViewerBattleSlot=0,
                CurrentRound=1,MaximumRoundCount=4,EmpirePlayingIndex=2,AttackerEmpireIndex=2,DefenderEmpireIndex=1,
                ViewerTurn=new(){EmpireIndex=2,OwnContenderVerified=true,ViewerRole="Attacker",OwnGroupRole="Attacker",
                    BattleState="ContenderRound",PlayerControlEnabled=true,ForceAIControl=false,AutoDeploy=false,
                    VisibleReinforcementEdges=[15],OwnReserveQueuesComplete=true,CurrentTurn=1,OwnReserves=[]},
                Report=new(){Available=true,SimulationBattleState="ContenderRound",RoundCount=1,
                    Units=[new(){UnitGuid=22,ArmyGuid=21,BattleUnitGuid=23,EmpireIndex=2,BattleUnitState="Deployed"}]}};
            if(joined){
                battle.Report.Units.Add(new(){UnitGuid=12,ArmyGuid=11,BattleUnitGuid=13,EmpireIndex=2,TileIndex=15,
                    Column=7,Row=1,ViewerTurn=new(),BattleUnitState="Deploying",IsUndeployed=true,HealthRatio=1,IsVisibleToViewer=true});
                battle.ViewerTurn.OwnReserves.Add(new(){Units=[13],Reorderable=[13],EntryAvailable=true});
            }
            v.Military.ActiveBattles.Add(battle);
            return v;
        }
        static string Message(EmpireCompleteHumanView before,EmpireCompleteHumanView after,byte code=1){
            var command=new GameActionCommandDto {ActionId="join",ActionType="goto_and_join_battle",Parameters=new(){
                ["armyGuid"]="11",["battleGuid"]="31",["tileIndex"]="15",["maxTurns"]="1",["acceptDirectTransition"]="true"}};
            var outcome=new GameActionResultDto{ActionId=command.ActionId,ActionType=command.ActionType,
                OrderType="OrderGoToAndJoinBattle",PathResultStatus="Success",Succeeded=true,OrderResponse="Valid",
                PostOrderResponse="Valid",PostOrderResponseValue=code};
            return SimulationOrderToolHandler.JoinedReserveAtEdge(command,outcome,2,before,after);
        }
        run("A newly joined army uses its own reserve ID and observed entry cell",()=>{
            var a=Frame(false);var b=Frame(true);
            Assert(Message(a,b)==" F5 reserve battleUnitId=13 at (7,1) is awaiting deployment. Recheck the current queue before deploy_reserve.",
                "The reserve hint needs the exact own battle member.");
            Assert(Message(a,b,0).Length==0,"An invalid native response byte cannot support a reserve hint.");
            b.Military.ActiveBattles.Single().ViewerTurn.OwnReserveQueuesComplete=false;
            Assert(Message(a,b).Length==0,"An incomplete queue cannot identify deployment status.");
        });
        run("Reserve details require a new own member in the same battle and load",()=>{
            var a=Frame(false);var b=Frame(true);var last=b.Military.ActiveBattles.Single();
            var unit=last.Report.Units.Last();
            unit.IsVisibleToViewer=false;Assert(Message(a,b).Length==0,"Hidden member emitted.");unit.IsVisibleToViewer=true;
            unit.UnitGuid=20;Assert(Message(a,b).Length==0,"Unrelated member emitted.");unit.UnitGuid=12;
            b.Meta.LoadId="other";Assert(Message(a,b).Length==0,"Previous load reused.");b.Meta.LoadId=a.Meta.LoadId;
            last.Report.Units.Add(unit);Assert(Message(a,b).Length==0,"Duplicate member emitted.");
        });
        static EmpireCompleteHumanView Siege(){
            var v=Frame(false);var battle=v.Military.ActiveBattles.Single();
            battle.BattleState=battle.ViewerTurn.BattleState=battle.Report.SimulationBattleState="Siege";
            v.Military.ActiveSieges.Add(new(){BattleGuid=31,ViewerBattleSlot=0,SettlementGuid=49,SiegeState="WaitTurn",
                IsVisibleToViewer=true,SiegeDataSource="Merged",ViewerRole="Besieger",BesiegerEmpireIndex=2,DefenderEmpireIndex=1,
                TileIndex=17,Column=1,Row=2,SettlementName="unavailableName"});
            return v;
        }
        run("A siege participant can return to the battle when the map cannot confirm a city",()=>{
            var v=Siege();string text=LiveMapDatabase.ExecuteMapCity(v,"49",null);
            Assert(text.StartsWith("ERROR:") && text.Contains("targetId=\"battle:31\"") && !text.Contains("unavailableName") &&
                !text.Contains("(1,2)") && LiveMapDatabase.ResolveMapCity(v,"49")==default,"Siege routing affected map visibility.");
            Assert(!LiveMapDatabase.ExecuteMapCity(v,"49","site").Contains("battle:31"),"Map preview offered a siege route.");
        });
        run("Outdated, hidden or mismatched siege records cannot route a city query",()=>{
            var v=Siege();var row=v.Military.ActiveSieges.Single();
            bool Route()=>LiveMapDatabase.ExecuteMapCity(v,"49",null).Contains("battle:31");
            row.SiegeDataStale=true;Assert(!Route(),"Stale siege hint.");row.SiegeDataStale=false;
            row.IsVisibleToViewer=false;Assert(!Route(),"Hidden siege hint.");row.IsVisibleToViewer=true;
            row.BesiegerEmpireIndex=3;Assert(!Route(),"Other seat siege hint.");row.BesiegerEmpireIndex=2;
            v.Military.ActiveSieges.Add(row);Assert(!Route(),"Duplicate siege hint.");
        });
    }
}
