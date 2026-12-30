using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void GroupWithdrawal277Tests(Action<string,Action> run,Func<int,(EmpireCompleteHumanView Before,
        EmpireCompleteHumanView After,GameActionCommandDto Command,GameActionResultDto Ticket)> pair)
    {
        const string basic="Your new battle report confirms withdrawal from battle 2078. "+
            "Own group Defender. Native result Defeat, Retreat. Reported rounds 0. "+
            "[Stage=AftermathConfirmed; ReportPin=check_reports; AckOrder=separate; TurnRelease=separate]";
        const string extra=" Own roster | armyId=1480, same 3 members | F99 O56 (0,0) battle-locked | "+
            "F105 O58 (2,0) retreating, battle lock clear.";
        const string guidance=" Cause of position change unverified. Recheck military before acting.";
        const string gap=" No matching map marker reported there.";
        static void Set(TurnNotificationDto n,string k,object val)
        {
            n.Payload[k]=val;n.Fields[k]=Convert.ToString(val,System.Globalization.CultureInfo.InvariantCulture)!;
        }
        static ArmyCompleteState Army(EmpireCompleteHumanView v)=>v.Military.OwnArmies[0];
        static BattleCompleteState Battle(EmpireCompleteHumanView v)=>v.Military.ActiveBattles.Single();
        static TurnNotificationDto Note(EmpireCompleteHumanView v)=>v.EventsAndNotifications.RecentNotifications.Single(n=>n.Category=="BattleAftermath");
        static HexTileCompleteState Tile(EmpireCompleteHumanView v)=>v.Map.ExploredHexTiles[Army(v).TileIndex];
        var hp=new[]{.044f,.455f,.9f};
        (EmpireCompleteHumanView,EmpireCompleteHumanView,GameActionCommandDto,GameActionResultDto) Setup(int seat)
        {
            var (a,z,cmd,ticket)=pair(seat);
            foreach(var v in new[]{a,z})
            {
                bool post=v==z;
                v.Meta.EmpireGuid=(ulong)(100+seat);
                v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(post?5:1);
                v.Meta.SeatObservationSequence=post?58:56;
                var m=v.Military;
                m.OwnArmyCount=m.OwnArmiesTotalCount=1;
                m.VisibleForeignArmyCount=m.VisibleForeignArmiesTotalCount=0;
                var own=Army(v);
                own.State="Idle";own.IsLocked=!post;own.IsRetreating=post;own.IsAutoExplore=false;
                own.ViewerBattleSlot=post?null:0;
                own.TileIndex=own.Column=post?2:0;own.Row=0;own.TerritoryIndex=1;
                Tile(v).TerritoryIndex=1;Tile(v).VisibleArmyGuid=post?0UL:own.ArmyGuid;
                own.OwnCondition=new(){OwnRosterVerified=true,IsLockedByBattle=!post,HasGoToAction=false,CanFurtherGoToAction=false};
                own.UnitsTotalCount=3;
                own.Units=hp.Select((h,i)=>new UnitCompleteState{UnitGuid=(ulong)(9001+i),HealthRatio=h,
                    DefinitionName="private-unit",CustomName="private-name"}).ToList();
                if(post)own.Units.Reverse();
            }
            var old=Battle(a);
            old.DefenderMainArmyGuid=1480;old.DefenderConfirmationReady=false;old.IsAmbush=false;
            old.ViewerBattleSlot=0;old.ViewerTurn.AutoDeploy=false;
            old.Report.Defender=new(){LeaderEmpireIndex=seat,ArmyGuid=1480,Role="Defender"};
            old.Report.Units=hp.Select((h,i)=>new BattleReportUnitDto{EmpireIndex=seat,HealthRatio=h,ArmyGuid=1480,
                BattleUnitGuid=(ulong)(8101+i),UnitGuid=(ulong)(9001+i),BattleUnitState="BeforeBattle",IsVisibleToViewer=true}).ToList();
            var notice=Note(z);notice.Status=notice.Flags="None";
            Set(notice,"DefenderUnits",3);Set(notice,"OwnGroupRole","Defender");
            z.Military.ReportAcknowledgements.Add(new(){Viewer=seat,Turn=39,Phase="None",Action=BattlePin.Action,
                OwnParticipationVerified=true,ReportId=new string('a',64),ResultBattleGuid=2078});
            return (a,z,cmd,ticket);
        }
        static (OrderOutcomeKind Outcome,string Feedback) Read(EmpireCompleteHumanView a,EmpireCompleteHumanView z,
            GameActionCommandDto cmd,GameActionResultDto ticket) =>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(a.Meta.EmpireIndex,cmd,ticket,a,z);

        run("Withdrawal277.1 / same full roster, live marker present or absent, original journal intact",()=>
        {
            foreach(int seat in Enumerable.Range(0,4))
            foreach(bool missing in new[]{false,true})
            foreach(bool wire in new[]{false,true})
            {
                var (a,z,c,t)=Setup(seat);
                if(!missing)Tile(z).VisibleArmyGuid=1480;
                if(wire)
                {
                    a=JsonSerializer.Deserialize<EmpireCompleteHumanView>(JsonSerializer.Serialize(a))!;
                    z=JsonSerializer.Deserialize<EmpireCompleteHumanView>(JsonSerializer.Serialize(z))!;
                }
                var observed=Read(a,z,c,t);
                string expected=basic+extra+(missing?gap:" Matching map marker.")+guidance;
                Assert(basic.Length==223 && observed.Outcome==OrderOutcomeKind.Applied && observed.Feedback==expected &&
                    Read(a,z,c,t)==observed && !observed.Feedback.Contains("private-"),"same-seat observation only");
                var line=PlayerOrderObservation.Capture(seat,39,a,new(true,observed.Feedback,[(c,t)],z));
                Assert(line?.Returned is {} end &&
                    end.GetProperty("Selections")[0].GetProperty("OwnRetreatResult").EnumerateObject().Count()==8 &&
                    !end.GetRawText().Contains("1480") && !end.GetRawText().Contains("9001"),"no journal expansion");
            }
        });
        run("Withdrawal277.2 / evidence gaps retain the original signed result",()=>
        {
            var cases=new Action<EmpireCompleteHumanView,EmpireCompleteHumanView>[]
            {
                (a,z)=>z.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence,
                (a,z)=>z.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc, (_,z)=>z.Meta.EmpireGuid=0,
                (a,_)=>Battle(a).ViewerBattleSlot=1, (a,_)=>Army(a).ViewerBattleSlot=null,
                (a,_)=>Battle(a).Report.Defender.LeaderEmpireIndex=1, (a,_)=>Battle(a).Report.DefenderEmpireIndex=1,
                (a,_)=>Battle(a).DefenderMainArmyGuid=1760, (a,_)=>Battle(a).Report.Defender.ArmyGuid=2200,
                (a,_)=>Battle(a).Report.Units[0].ArmyGuid=2000, (a,_)=>Battle(a).Report.Units[0].IsDead=true,
                (a,_)=>Battle(a).Report.Units[1].BattleUnitGuid=8101,
                (a,_)=>Battle(a).Report.Units[1].HealthRatio=.5f,
                (a,_)=>Battle(a).Report.Units[0].IsVisibleToViewer=false,
                (a,_)=>Battle(a).Report.Units[0].EmpireIndex=1,
                (a,_)=>Battle(a).Report.Units.Add(new(){EmpireIndex=1,UnitGuid=9001}),
                (a,_)=>Army(a).OwnCondition.IsLockedByBattle=null, (_,z)=>Army(z).IsLocked=true,
                (_,z)=>Army(z).IsRetreating=false, (_,z)=>Army(z).IsAutoExplore=true,
                (_,z)=>Army(z).OwnCondition.HasGoToAction=true, (_,z)=>Army(z).GoToDestinationTileIndex=2,
                (_,z)=>Army(z).OwnCondition.OwnRosterVerified=null, (_,z)=>Army(z).UnitsTotalCount=4,
                (_,z)=>Army(z).Units[0].UnitGuid=9001, (_,z)=>Army(z).Units[2].UnitGuid=7777,
                (_,z)=>Army(z).Units[1].HealthRatio=0, (_,z)=>Army(z).Units[1].HealthRatio=float.NaN,
                (_,z)=>z.Military.OwnSquadrons.Add(new(){Units={new(){UnitGuid=9002}}}),
                (_,z)=>{z.Military.OwnArmies.Add(new(){OwnerEmpireIndex=2,ArmyGuid=2801,TileIndex=1,
                    Units={new(){UnitGuid=9001}}});z.Military.OwnArmyCount=z.Military.OwnArmiesTotalCount=2;},
                (_,z)=>z.Military.OwnArmiesTotalCount=2,
                (_,z)=>{z.Military.VisibleForeignArmies.Add(new(){TileIndex=2,ArmyGuid=1800});
                    z.Military.VisibleForeignArmyCount=z.Military.VisibleForeignArmiesTotalCount=1;},
                (_,z)=>z.Military.ReportAcknowledgements.Clear(), (_,z)=>z.Military.ReportAcknowledgements[0].Viewer=1,
                (_,z)=>Note(z).ParticipantVerdictNotificationId=null, (_,z)=>Set(Note(z),"DefenderUnits",2),
                (_,z)=>Set(Note(z),"DefenderDeadUnits",1), (_,z)=>Set(Note(z),"OwnGroupRole","Attacker"),
                (a,_)=>Tile(a).VisibleArmyGuid=0, (_,z)=>Tile(z).VisibleArmyGuid=1111,
                (_,z)=>Tile(z).VisibilityState="ExploredFogged", (_,z)=>Tile(z).Column=3,
                (_,z)=>z.Map.ExploredHexTiles[0].VisibleArmyGuid=1480,
                (_,z)=>z.Map.ExploredHexTiles.Add(Tile(z)),
                (_,z)=>{Army(z).TileIndex=Army(z).Column=0;Tile(z).TerritoryIndex=1;}
            };
            for(int i=0;i<cases.Length;i++)
            {
                var (a,z,c,t)=Setup(2);
                cases[i](a,z);
                var r=Read(a,z,c,t);
                Assert(r.Outcome==OrderOutcomeKind.Applied && r.Feedback==basic,"supplement must be withheld "+i);
            }
        });
        run("Withdrawal277.3 / location or members cannot replace the matched ticket or report",()=>
        {
            foreach(var edit in new Action<EmpireCompleteHumanView,GameActionResultDto>[]
            {
                (z,_)=>z.Meta.LoadId="reloaded", (z,_)=>z.Meta.EmpireIndex=1, (z,_)=>z.Meta.Turn++,
                (z,_)=>z.Meta.EmpireGuid++, (z,_)=>z.EventsAndNotifications.RecentNotifications.Clear(),
                (z,_)=>Set(Note(z),"VictoryType","Surrender"), (z,_)=>Set(Note(z),"BattleGUID",7801UL),
                (_,t)=>t.ActionId="another", (_,t)=>t.PostOrderResponseValue=2, (_,t)=>t.IsTimeout=true
            })
            {
                var (a,z,c,t)=Setup(2);
                edit(z,t);
                var r=Read(a,z,c,t);
                Assert(r.Outcome!=OrderOutcomeKind.Applied && !r.Feedback.Contains("Own roster"),"no inferred withdrawal");
            }
        });
    }
}
