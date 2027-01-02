using System.Globalization;
using HumankindArena.Contracts;
using Sim = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // The two notifications, actor and city are fixed. Change only the city flag
    // format, or carry the same battle notification into the next turn.
    private static void RunBattleSiegeFlags288(Action<string,Action> run)
    {
        static (OrderOutcomeKind Outcome,string Feedback) Read(string? flags,bool boundary,bool cityNotice=true)
        {
            static EmpireCompleteHumanView View(int turn,int frame)=>new(){
                Meta=new(){GameId="siege-test",LoadId="load",Turn=turn,EmpireIndex=0,IsAlive=true,EmpireGuid=20,
                    NumberOfMajorEmpires=4,SandboxFrame=frame,WorldWidth=6,WorldHeight=4,BridgeVersion=ArenaRelease.Current,
                    KnownFameStandings=[new(){EmpireIndex=0,IsSelf=true,IsAlive=true},new(){EmpireIndex=1,IsAlive=true}]},
                Map=new(){TotalWorldTiles=24,HexTilesIncluded=true,
                    ExploredHexTiles=[new(){TileIndex=8,Column=2,Row=1,VisibilityState="LiveVisible"}]}
            };
            var before=View(3,10);var after=View(boundary?4:3,14);
            before.Meta.IsReady=boundary;
            before.Military.ActiveBattles.Add(new(){BattleGuid=55,BattleType="Siege",BattleState="Siege",
                AttackerEmpireIndex=0,DefenderEmpireIndex=1,AttackerMainArmyGuid=21,ViewerBattleSlot=0,
                ViewerTurn=new(){EmpireIndex=0,BattleState="Siege",ViewerRole="Attacker",OwnGroupRole="Attacker",
                    OwnContenderVerified=true}});
            before.Military.ActiveSieges.Add(new(){BattleGuid=55,SiegeGuid=66,SettlementGuid=77,ViewerRole="Besieger",
                BesiegerEmpireIndex=0,DefenderEmpireIndex=1,TileIndex=8,Column=2,Row=1,SiegeState="WaitTurn",
                CanLaunchAssault=true,IsVisibleToViewer=true,WaitingForBesiegerFirstAction=false});
            after.Settlements.Add(new(){SettlementGuid=77,Status="City",Name="Test",CityFlags=flags,
                TileIndex=8,Column=2,Row=1});
            void Note(int id,string type,Dictionary<string,object> values)
            {
                var message=new TurnNotificationDto{NotificationId=id,Category=type,DataType=type+"NotificationData",
                    ViewerEmpireIndex=0,FirstSeenTurn=3,Turn=3,ObservedAtTurn=after.Meta.Turn,IsNewThisTurn=!boundary,
                    Flags=boundary?"UsedToBeDeletionLocked":"",Payload=values,PayloadComplete=true};
                foreach(var item in values)message.Fields[item.Key]=Convert.ToString(item.Value,CultureInfo.InvariantCulture)!;
                after.EventsAndNotifications.RecentNotifications.Add(message);
            }
            Note(101,"BattleAftermath",new(){["BattleGUID"]=55UL,["AttackerEmpireIndex"]=0,["DefenderEmpireIndex"]=1,
                ["OwnGroupRole"]="Attacker",["AttackerResult"]="Victory",["VictoryType"]="Extermination",
                ["AttackerUnits"]=2,["AttackerDeadUnits"]=0,["NumberOfRounds"]=1,["WasSiege"]=true,["WasAmbush"]=false});
            if(cityNotice)Note(102,"CityOwnerChanged",new(){["CityGUID"]=77UL,["NewEmpireIndex"]=0,["TileIndex"]=8});
            after.EventsAndNotifications.NotificationCount=after.EventsAndNotifications.RecentNotifications.Count;
            var cmd=new GameActionCommandDto{ActionId="siege-test",ActionType="manage_siege",
                Parameters=new(){["battleGuid"]="55",["decision"]="assault"}};
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,
                OrderType="OrderBattleLaunchCityAssault",Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",
                PostOrderResponseValue=1,OutcomeKind=OrderOutcomeKind.PendingOrUnverified};
            return Sim.VerifySimulationStateDiffOutcome(0,cmd,ticket,before,after);
        }

        foreach(bool boundary in new[]{false,true}){
            string prefix="R288 battle siege flags "+(boundary?"next-turn":"same-turn");
            run(prefix+" still besieged blocks a capture verdict in either representation",()=>{
                foreach(string flags in new[]{"Besieged","Captured, Besieged","besieged, Captured","1","3","5","7"," 3 "}){
                    var result=Read(flags,boundary);
                    Assert(result.Outcome==OrderOutcomeKind.PendingOrUnverified &&
                        !result.Feedback.Contains("captured city") && !result.Feedback.Contains("Stage=City"),
                        "Still-besieged city reported captured for flags "+flags);
                }
            });
            run(prefix+" clear bit retains prior evidence and still needs a city notice",()=>{
                foreach(string flags in new[]{"None","0","4"}){
                    var clean=Read(flags,boundary);
                    Assert(clean.Outcome==OrderOutcomeKind.Applied && clean.Feedback.Contains("assault captured city 77.") &&
                        clean.Feedback.Contains("Stage=CityControlTransferred"),"Clear siege bit lost a valid city notice.");
                }
                var named=Read("Captured",boundary);
                Assert(named.Outcome==OrderOutcomeKind.Applied && named.Feedback.Contains("Stage=CityOccupied") &&
                    Read("2",boundary)==named && Read("6",boundary)==named,
                    "Capture bit alone or with another mode changed the occupied city receipt.");
                Assert(Read("2",boundary,false).Outcome==OrderOutcomeKind.PendingOrUnverified,
                    "Numeric capture flags supplied missing ownership evidence.");
            });
        }
    }
}
