using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    static void RunPendingRoundNotice(Action<string,Action> run)
    {
        EmpireCompleteHumanView Make(bool post)
        {
            int frame=post?978:972,y=post?23:22;
            return new(){
                Meta=new(){EmpireIndex=0,GameId="game",LoadId="load",SandboxFrame=frame,WorldSeed=null,
                    BridgeVersion="0.6.20",Turn=148,SeatObservationSequence=frame+9,IsAlive=true,WorldWidth=76,
                    WorldHeight=43,CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame)},
                UnavailableSections=[],
                Military=new(){ActiveBattles=[new(){BattleGuid=7996,CurrentRound=0,BattleState="ContenderRound",IsFinished=false,
                    ViewerTurn=new(){EmpireIndex=0,CurrentTurn=0,BattleState="ContenderRound",OwnContenderVerified=true},
                    Report=new(){Available=true,RoundCount=0,SimulationBattleState="ContenderRound",Units=[
                        new(){BattleUnitGuid=8001,UnitGuid=7705,ArmyGuid=7706,EmpireIndex=0,IsVisibleToViewer=true,
                            DefinitionName="Unit_A",TileIndex=y*76+23,Column=23,Row=y,CanMove=!post,ViewerTurn=new(){
                                MovementRatio=post?0:1,IsTurnFinished=post,
                                OwnRoundActions=new(){EnumType="BattleUnitAction",MaskHex=post?"0x10001":"0x0",
                                    Names=post?["HasMoved","HasEndedRound"]:[]}}}
                    ]}}]}
            };
        }
        run("SR37 observed movement without a matching event can still end this unit's own battle round",()=>{
            for(int i=0;i<45;i++){
                var a=Make(false);var b=Make(true);
                var first=a.Military.ActiveBattles[0];var second=b.Military.ActiveBattles[0];
                var old=first.Report.Units[0];var now=second.Report.Units[0];
                var flags=now.ViewerTurn.OwnRoundActions;
                int wanted=25*76+24;
                switch(i){
                    case 1:Array.Reverse(flags.Names);break;
                    case 2:a.Meta.GameId="else";break;
                    case 3:b.Meta.LoadId="different";break;
                    case 4:b.Meta.Turn++;break;
                    case 5:b.Meta.EmpireIndex=1;break;
                    case 6:b.Meta.SandboxFrame=a.Meta.SandboxFrame;break;
                    case 7:a.Meta.SeatObservationSequence=b.Meta.SeatObservationSequence;break;
                    case 8:a.Meta.CapturedAtUtc=b.Meta.CapturedAtUtc;break;
                    case 9:b.Meta.WorldSeed=1;break;
                    case 10:b.UnavailableSections.Add("Military");break;
                    case 11:second.IsFinished=true;break;
                    case 12:second.CurrentRound=second.Report.RoundCount=1;break;
                    case 13:second.ViewerTurn.CurrentTurn++;break;
                    case 14:first.ViewerTurn.OwnContenderVerified=null;break;
                    case 15:first.ViewerTurn.EmpireIndex=3;break;
                    case 16:second.ViewerTurn.BattleState="Result";break;
                    case 17:second.Report.SimulationBattleState="Result";break;
                    case 18:second.Report.Available=false;break;
                    case 19:second.Report.Units.Add(now);break;
                    case 20:second.Report.Units.Add(new(){UnitGuid=now.UnitGuid,BattleUnitGuid=2});break;
                    case 21:now.ArmyGuid++;break;
                    case 22:now.UnitGuid++;break;
                    case 23:now.IsVisibleToViewer=false;break;
                    case 24:now.IsDead=true;break;
                    case 25:now.IsUndeployed=true;break;
                    case 26:now.EmpireIndex=2;break;
                    case 27:now.Column++;break;
                    case 28:now.TileIndex=old.TileIndex;now.Row=old.Row;break;
                    case 29:wanted=now.TileIndex;break;
                    case 30:now.CanMove=true;break;
                    case 31:now.ViewerTurn.IsTurnFinished=false;break;
                    case 32:now.ViewerTurn.MovementRatio=null;break;
                    case 33:now.ViewerTurn.MovementRatio=0.1f;break;
                    case 34:flags.MaskHex="0x1";break;
                    case 35:flags.Names=["HasMoved"];break;
                    case 36:flags.Names=["HasMoved","HasMoved"];break;
                    case 37:flags.EnumType="Other";break;
                    case 38:old.ViewerTurn.MovementRatio=0;break;
                    case 39:old.ViewerTurn.OwnRoundActions.Names=["HasMoved"];break;
                    case 40:old.ViewerTurn.IsTurnFinished=true;break;
                    case 41:old.CanMove=null;break;
                    case 42:old.DefinitionName="Other";break;
                    case 43:b.Military.ActiveBattles.Add(second);break;
                    case 44:b.Meta.BridgeVersion="0.6.19";break;
                }
                string note=SimulationOrderToolHandler.PendingRoundNotice(0,a,b,7996,8001,wanted);
                Assert(i<2?note==" F978 unit 8001 has finished battle round 0. MovementRatio=0, CanMove=False. "+
                    "Do not retry this unit this round. Refresh battle:7996:roster before another order.":note=="","notice "+i);
            }
        });
    }
}
