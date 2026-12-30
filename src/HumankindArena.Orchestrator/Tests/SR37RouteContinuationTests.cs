using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunRouteContinuationTests(Action<string,Action> run)
    {
        EmpireCompleteHumanView Frame(bool later)
        {
            var v=FieldView(0);var m=v.Meta;m.BridgeVersion=ArenaRelease.Current;m.EmpireIndex=0;
            m.GameId="g";m.LoadId="l";m.Turn=10;m.SandboxFrame=later?275:259;m.SeatObservationSequence=later?43:42;
            m.WorldWidth=76;m.WorldHeight=43;v.UnavailableSections.Clear();
            v.Military.OwnArmies=[new(){OwnerEmpireIndex=0,ArmyGuid=687,Column=later?72:0,Row=later?31:32,
                TileIndex=later?2428:2432,State="Idle",GoToDestinationTileIndex=2045,MovementSpeed=4,UnitsTotalCount=1,
                OwnCondition=new(){OwnRosterVerified=true,HasGoToAction=true,CanFurtherGoToAction=!later},
                Units=[new(){UnitGuid=688,MovementRatio=later?0:1,MovementRatioExact=later?0:1}]}];
            return v;
        }
        string Read(EmpireCompleteHumanView a,EmpireCompleteHumanView b)=>
            RouteContinuation.Notice(a,b,ArmyReadinessOptions.Continuing(a)??[]);
        static void MarkOwn(EmpireCompleteHumanView v)
        {
            var m=v.Meta;
            m.IsAlive=true;m.WorldSeed=null;m.EmpireGuid=1;m.NumberOfMajorEmpires=4;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);
            v.Military.OwnSquadrons=[];v.Military.VisibleForeignArmies=[];v.Settlements=[];
            v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=v.Military.OwnArmies.Count;
            v.Map.HexTilesIncluded=true;v.Map.ExploredHexTiles=[];
            foreach(var row in v.Military.OwnArmies){
                row.IsLocked=false;row.IsAutoExplore=false;row.OwnCondition.IsLockedByBattle=false;
                row.Units[0].DefinitionName="Example";
                v.Map.ExploredHexTiles.Add(new(){TileIndex=row.TileIndex,Column=row.Column,Row=row.Row,
                    VisibilityState="LiveVisible",VisibleArmyGuid=row.ArmyGuid});
            }
        }
        RunMixedContinuation285(run,Frame,MarkOwn);
        RunArrivalReadings281(run,Frame,MarkOwn);
        run("SR37 continue_routes separates the own roster, map flag and GoTo in a valid group receipt",()=>{
            const string arrived="At destination, route ended.";
            for(int n=0;n<21;n++){
                var a=Frame(false);var b=Frame(true);var end=b.Military.OwnArmies[0];
                end.TileIndex=2045;end.Column=69;end.Row=26;
                bool group=n is 2 or 3 or 5 or 17 or 18 or 19 or 20;
                bool active=n is not (4 or 5);
                end.OwnCondition.HasGoToAction=active;
                if(!active)end.GoToDestinationTileIndex=null;
                if(group)foreach(var v in new[]{a,b}){
                    bool later=v==b;
                    v.Military.OwnArmies.Add(new(){OwnerEmpireIndex=0,ArmyGuid=777,State="Idle",
                        TileIndex=later?2429:2433,Column=later?73:1,Row=later?31:32,GoToDestinationTileIndex=2046,
                        OwnCondition=new(){HasGoToAction=true,CanFurtherGoToAction=!later,OwnRosterVerified=true},
                        UnitsTotalCount=1,Units=[new(){UnitGuid=778,MovementRatio=later?0:1,MovementRatioExact=later?0:1}]});
                }
                MarkOwn(a);MarkOwn(b);
                var cell=b.Map.ExploredHexTiles[0];
                var cmd=new GameActionCommandDto{ActionId="test",ActionType="further_actions",
                    Parameters=new(){{"armyIds",group?"687,777":"687"},{"origins",group?"2432,2433":"2432"}}};
                var ticket=new GameActionResultDto{ActionId="test",ActionType="further_actions",Succeeded=true,
                    OrderType="OrderFurtherActions",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
                switch(n){
                    case 1:case 3:case 19:cell.VisibleArmyGuid=0;break;
                    case 6:cell.VisibilityState="ExploredFogged";break;
                    case 7:b.Map.ExploredHexTiles.Add(cell);break;
                    case 8:cell.VisibleArmyGuid=100;break;
                    case 9:end.IsLocked=true;break;
                    case 10:end.IsRetreating=true;break;
                    case 11:end.GoToDestinationTileIndex=2046;break;
                    case 12:end.OwnCondition.CanFurtherGoToAction=true;break;
                    case 13:end.Units[0].UnitGuid=999;break;
                    case 14:b.Meta.LoadId="another";break;
                    case 15:b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence;break;
                    case 16:cmd.Parameters["origins"]="2428";break;
                    case 17:cmd.Parameters["armyIds"]="687";break;
                    case 18:b.Military.OwnArmies[1].TileIndex=2045;
                        b.Military.OwnArmies[1].Column=69;b.Military.OwnArmies[1].Row=26;
                        b.Map.ExploredHexTiles.RemoveAt(1);break;
                    case 20:a.Military.OwnArmies[1].GoToDestinationTileIndex=2045;
                        b.Military.OwnArmies[1].GoToDestinationTileIndex=2045;break;
                }
                if(n==19)end.OwnCondition.IsLockedByBattle=true;
                var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,a,b);
                string msg=result.Feedback;
                bool pending=n is >=11 and <=17;
                Assert(result.Outcome==(pending?OrderOutcomeKind.PendingOrUnverified:OrderOutcomeKind.Applied),
                    "Changed group adjudication "+n);
                Assert(msg.Contains(arrived)==!active &&
                    msg.Contains("GoTo remains active.")==(n is 0 or 1 or 2 or 3 or 20) &&
                    msg.Contains("No matching map flag.")==(n is 1 or 3) &&
                    msg.Contains("Route completion unconfirmed.")==(n is 0 or 2 or 20),"Mixed endpoint evidence "+n);
                if(group && !pending){
                    Assert(msg.Contains("armyId=777 ") && msg.Contains("Route still active, destination not reached."),
                        "Another active route was lost.");
                    Assert(msg.Contains("armyId=687 ")==(n is not (18 or 19)),"Endpoint attributed to the wrong actor.");
                }
                if(pending)Assert(!msg.Contains("Own routes F"),"Pending evidence gained a route receipt.");
            }
        });
        run("SR37 one new settlement or a changed route cannot confirm a missing army",()=>{
            for(int k=0;k<5;k++){
                var a=Frame(false);var b=Frame(true);
                foreach(var v in new[]{a,b}){
                    v.Meta.IsAlive=true;v.Meta.EmpireGuid=1;v.Meta.WorldSeed=null;v.Meta.NumberOfMajorEmpires=4;
                    v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(v.Meta.SandboxFrame);
                    v.Military.OwnArmies[0].Units[0].DefinitionName="Example";
                    v.Military.OwnSquadrons=[];v.Settlements=[];v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=1;
                }
                var cmd=new GameActionCommandDto{ActionId="test",ActionType="further_actions",
                    Parameters=new(){{"armyIds","687"},{"origins","2432"}}};
                var ticket=new GameActionResultDto{ActionId="test",ActionType="further_actions",Succeeded=true,
                    OrderType="OrderFurtherActions",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
                if(k==1){b.Military.OwnArmies.Clear();b.Military.OwnArmyCount=b.Military.OwnArmiesTotalCount=0;
                    b.Settlements.Add(new(){SettlementGuid=50,Status="Camp",TileIndex=70});}
                if(k==2)b.Military.OwnArmies[0].GoToDestinationTileIndex=2046;
                if(k==3)b.Military.OwnArmies[0].Units[0].UnitGuid=901;
                if(k==4)b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence;
                var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,a,b);
                Assert(result.Outcome==(k==0?OrderOutcomeKind.Applied:OrderOutcomeKind.PendingOrUnverified),
                    "Unrelated change proved a route or a moving own army was lost.");
            }
        });
        run("SR37 continuation reports the same destination, changing position and observed movement",()=>{
            var a=Frame(false);var b=Frame(true);var army=b.Military.OwnArmies.Single();
            Assert(Read(a,b)=="\nOwn routes F259 -> F275 | armyId=687 (0,32) -> (72,31), destination (69,26). "+
                "Route still active, destination not reached. All units have 0 movement left.",Read(a,b));
            army.Units[0].MovementRatioExact=null;
            Assert(Read(a,b).Contains("Route still active") && !Read(a,b).Contains("0 movement"),"unknown movement became zero");
            army.OwnCondition.HasGoToAction=false;army.GoToDestinationTileIndex=null;
            Assert(Read(a,b).Contains("Route ended away from its destination."),"early stop");
            army.TileIndex=2045;army.Column=69;army.Row=26;
            Assert(Read(a,b).Contains("At destination, route ended."),"arrival");
        });
        run("SR37 active GoTo at listed tile reports own roster only when the visible flag is explicitly empty",()=>{
            EmpireCompleteHumanView Visit(bool end){
                var v=Frame(end);
                v.Meta.IsAlive=true;v.Meta.WorldSeed=null;
                v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(end?275:259);
                var unit=v.Military.OwnArmies.Single();
                if(end){unit.TileIndex=2045;unit.Column=69;unit.Row=26;}
                v.Map.HexTilesIncluded=true;
                v.Map.ExploredHexTiles=[new(){TileIndex=unit.TileIndex,Column=unit.Column,Row=unit.Row,
                    VisibilityState="LiveVisible",VisibleArmyGuid=end?0UL:unit.ArmyGuid}];
                return v;
            }
            var left=Visit(false);var right=Visit(true);
            string expected="\nOwn routes F259 -> F275 | armyId=687 (0,32) -> (69,26), destination (69,26). "+
                "Own roster at the listed tile. No matching map flag. GoTo remains active. No further step available now. "+
                "Recheck view_panel(tab=\"military\") and map_hex(x=69,y=26) before reissuing. No follow-up action confirmed. All units have 0 movement left.";
            Assert(Read(left,right)==expected,"unexpected active-at-target notice");
            for(int n=0;n<14;n++){
                var a=Visit(false);var b=Visit(true);var now=b.Military.OwnArmies.Single();
                switch(n){
                    case 0:b.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";break;
                    case 1:b.Map.ExploredHexTiles[0].VisibleArmyGuid=10;break;
                    case 2:b.Map.ExploredHexTiles.Add(b.Map.ExploredHexTiles[0]);break;
                    case 3:b.Map.ExploredHexTiles.Add(new(){TileIndex=5,Column=5,Row=0,VisibilityState="LiveVisible",VisibleArmyGuid=687});break;
                    case 4:b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;break;
                    case 5:a.Map.ExploredHexTiles[0].VisibleArmyGuid=0;break;
                    case 6:b.Meta.WorldSeed=2;break;
                    case 7:now.OwnCondition.CanFurtherGoToAction=true;break;
                    case 8:now.GoToDestinationTileIndex=2046;break;
                    case 9:now.OwnCondition.OwnRosterVerified=false;break;
                    case 10:now.Units[0].UnitGuid=12;break;
                    case 11:b.Military.OwnArmies.Add(new(){OwnerEmpireIndex=0,ArmyGuid=77,TileIndex=2045});break;
                    case 12:b.Meta.LoadId="other";break;
                    case 13:b.Meta.EmpireIndex=1;break;
                }
                Assert(Read(a,b)=="","unbound target "+n);
            }
        });
        run("SR37 continuation never infers arrival for a stale frame, changed formation or mismatched tile",()=>{
            for(int n=0;n<17;n++){
                var a=Frame(false);var b=Frame(true);var old=a.Military.OwnArmies.Single();var now=b.Military.OwnArmies.Single();
                switch(n){
                    case 0:now.OwnCondition.CanFurtherGoToAction=null;break;
                    case 1:now.GoToDestinationTileIndex=2046;break;
                    case 2:now.OwnCondition.HasGoToAction=null;break;
                    case 3:now.Units[0].UnitGuid=82;break;
                    case 4:now.OwnCondition.OwnRosterVerified=false;break;
                    case 5:now.Column=73;break;
                    case 6:b.Military.OwnArmies.Add(now);break;
                    case 7:old.TileIndex=2428;old.Column=72;old.Row=31;break;
                    case 8:old.GoToDestinationTileIndex=null;break;
                    case 9:b.Meta.LoadId="l2";break;
                    case 10:b.Meta.SeatObservationSequence=42;break;
                    case 11:b.Meta.SandboxFrame=259;break;
                    case 12:b.Meta.WorldWidth=80;break;
                    case 13:b.UnavailableSections.Add("Military");break;
                    case 14:now.OwnerEmpireIndex=1;break;
                    case 15:now.UnitsTotalCount=2;break;
                    case 16:now.TileIndex=2045;now.Column=69;now.Row=26;break;
                }
                Assert(Read(a,b)=="","unbound continuation "+n);
            }
        });
    }
}
