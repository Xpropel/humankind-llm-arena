using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunEndRoundReport318Tests(Action<string,Action> run)
    {
        const string neutral=" Battle 99 closed | outcome unconfirmed (native type NoContest), "+
            "rounds=1, siege=False, own side losses=1/3, first observed T127.";

        static (EmpireCompleteHumanView Before,EmpireCompleteHumanView After,
            BattleCompleteState Battle,TurnNotificationDto Note,PendingReportAck Pin) Pair(bool defending=false)
        {
            var before=TacticalView(1);
            var after=TacticalView(1);
            foreach (var view in new[]{before,after})
            {
                view.Meta.BridgeVersion=ArenaRelease.Current;
                view.Meta.IsAlive=true;
                view.Meta.EmpireGuid=44;
                view.EventsAndNotifications=new(){NotificationCount=0,NotificationsTruncated=false,
                    UnreadableNotificationCount=0,RecentNotifications=[]};
            }
            before.Meta.IsReady=true;
            after.Meta.SandboxFrame++;
            var b=before.Military.ActiveBattles.Single();
            b.ViewerTurn.OwnContenderVerified=true;
            b.ViewerTurn.RequireManualBattles=true;
            b.ViewerTurn.OwnGroupRole=b.ViewerTurn.ViewerRole=defending?"Defender":"Attacker";
            b.Report.SimulationBattleState=b.BattleState;
            var n=EndNote(1,2);
            n.ViewerEmpireIndex=1;
            n.ObservedAtTurn=127;
            n.Status=n.Flags="None";
            n.Fields["OwnGroupRole"]=b.ViewerTurn.OwnGroupRole;
            n.Fields["VictoryType"]="NoContest";
            n.Fields["NumberOfRounds"]="1";
            n.Fields["WasAmbush"]="False";
            if (defending)
            {
                b.AttackerEmpireIndex=2;
                b.DefenderEmpireIndex=1;
                n.Fields["AttackerEmpireIndex"]="2";
                n.Fields["DefenderEmpireIndex"]="1";
                foreach (string name in new[]{"Result","Units","DeadUnits"})
                {
                    n.Fields["Defender"+name]=n.Fields["Attacker"+name];
                    n.Fields.Remove("Attacker"+name);
                }
            }
            var pin=new PendingReportAck{Action=BattlePin.Action,Viewer=1,Turn=127,ResultBattleGuid=99,
                Phase="None",OwnParticipationVerified=true,ReportId=new string('F',64)};
            after.Military.ActiveBattles.Clear();
            after.Military.ReportAcknowledgements.Add(pin);
            after.EventsAndNotifications.RecentNotifications.Add(n);
            after.EventsAndNotifications.NotificationCount=1;
            return (before,after,b,n,pin);
        }

        run("R318 a pinned NoContest report gives either participant a neutral end-round summary",()=>{
            foreach (bool defending in new[]{false,true})
            foreach (string raw in new[]{"Victory","Defeat","Draw"})
            {
                var p=Pair(defending);
                p.Note.Fields[p.Battle.ViewerTurn.OwnGroupRole+"Result"]=raw;
                Assert(SimulationOrderToolHandler.EndRoundAftermath(p.Before,p.After,p.Battle)==neutral,
                    "The report claimed a verdict, leaked a private field or omitted observed losses.");
            }
        });

        run("R318 end-round reports still require the current seat, frame and a single fresh delivery",()=>{
            foreach (Action<EmpireCompleteHumanView,EmpireCompleteHumanView,TurnNotificationDto> edit in new
                Action<EmpireCompleteHumanView,EmpireCompleteHumanView,TurnNotificationDto>[]
            {
                (_,a,_)=>a.Meta.EmpireIndex=2, (_,a,_)=>a.Meta.LoadId="another", (b,a,_)=>a.Meta.SandboxFrame=b.Meta.SandboxFrame,
                (_,_,n)=>n.ViewerEmpireIndex=2, (_,_,n)=>n.ObservedAtTurn=126, (_,_,n)=>n.Turn=126,
                (_,_,n)=>{n.FirstSeenTurn=126;n.IsNewThisTurn=false;},
                (_,_,n)=>n.Fields["BattleGUID"]="100", (_,_,n)=>n.Fields["OwnGroupRole"]="Defender",
                (_,_,n)=>n.Fields["AttackerDeadUnits"]="4", (_,a,_)=>a.EventsAndNotifications.NotificationsTruncated=true,
                (b,_,n)=>{b.EventsAndNotifications.RecentNotifications.Add(n);b.EventsAndNotifications.NotificationCount=1;},
                (b,a,_)=>a.Military.ActiveBattles.Add(b.Military.ActiveBattles.Single()),
                (_,a,_)=>a.Military.ActiveSieges.Add(new(){BattleGuid=99})
            })
            {
                var p=Pair();
                edit(p.Before,p.After,p.Note);
                Assert(SimulationOrderToolHandler.EndRoundAftermath(p.Before,p.After,p.Battle)=="",
                    "An active battle or an unrelated, stale or incomplete report reached the receipt.");
            }
        });

        run("R318 a missing, malformed or deduplicated battle pin never supplies a neutral summary",()=>{
            foreach (Action<EmpireCompleteHumanView,PendingReportAck> edit in new Action<EmpireCompleteHumanView,PendingReportAck>[]
            {
                (a,_)=>a.Military.ReportAcknowledgements.Clear(), (_,pin)=>pin.ReportId="invalid",
                (_,pin)=>pin.OwnParticipationVerified=false, (_,pin)=>pin.Turn=126, (_,pin)=>pin.Viewer=2,
                (_,pin)=>pin.ResultBattleGuid=100, (a,pin)=>a.Military.ReportAcknowledgements.Add(pin),
                (a,pin)=>a.Military.ReportAcknowledgements.Add(new(){ResultBattleGuid=100,ReportId=pin.ReportId})
            })
            {
                var p=Pair();
                edit(p.After,p.Pin);
                Assert(SimulationOrderToolHandler.EndRoundAftermath(p.Before,p.After,p.Battle)=="",
                    "An ambiguous pin established an end-round report.");
            }
        });

        run("R318 known end-round results stay intact and unrelated unknown resolutions stay silent",()=>{
            var p=Pair();
            string Read()=>SimulationOrderToolHandler.EndRoundAftermath(p.Before,p.After,p.Battle);
            foreach (string type in new[]{"None","Unknown","SiegeContinued","nocontest","NoContestX"})
            {
                p.Note.Fields["VictoryType"]=type;
                Assert(Read()=="","An unknown resolution borrowed the NoContest label.");
            }
            p.Note.Fields["VictoryType"]="Extermination";
            Assert(Read().Contains("closed | Victory (Extermination),",StringComparison.Ordinal),"A native win was lost.");
        });

        run("R318 only a verified manual end_round can carry the neutral same-turn report",()=>{
            const string prefix="Battle 99 recorded your end_round for round 1.";
            var p=Pair();
            var q=TacticalRules.Select(p.Before,99,0,-1,TacticalRules.EndRound)!;
            var cmd=new GameActionCommandDto{ActionId="finish",ActionType="battle_tactical",
                Parameters=TacticalRules.Bind(q,TacticalRules.EndRound)};
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="OrderBattleEndRound",OrderResponse="Valid",PostOrderResponse="Valid",
                PostOrderResponseValue=1,ObservedEndRound=q};
            (OrderOutcomeKind Outcome,string Feedback) Read()=>
                SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,p.Before,p.After);
            Assert(Read()==(OrderOutcomeKind.Applied,prefix+neutral),"A verified end_round lost the neutral report.");
            ticket.ObservedEndRound=null;
            var pending=Read();
            Assert(pending.Outcome==OrderOutcomeKind.PendingOrUnverified && !pending.Feedback.Contains("NoContest"),
                "An independent report replaced a missing native event.");
            ticket.ObservedEndRound=q;
            p.After.Military.ReportAcknowledgements.Clear();
            Assert(Read()==(OrderOutcomeKind.Applied,prefix),"A missing report invalidated a verified end_round.");
            p.After.Military.ReportAcknowledgements.Add(p.Pin);
            p.After.Meta.Turn=p.Note.FirstSeenTurn=p.Pin.Turn=128;
            p.Note.Turn=p.Note.ObservedAtTurn=128;
            Assert(Read()==(OrderOutcomeKind.Applied,prefix),"A later turn's report crossed the boundary.");
        });
    }
}
