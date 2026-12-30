using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal static partial class NonLethalTacticalImpact20Tests
{
    internal static void RunVisibleTileChecks(Action<string,Action> run)
    {
        EmpireCompleteHumanView Frame(bool late,bool tactical,bool moving=false)
        {
            var v=BuildTacticalFrame(late,moving);
            var b=v.Military.ActiveBattles.Single();
            b.ArenaSize=3;
            v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(v.Meta.SandboxFrame);
            v.Meta.SeatObservationSequence=v.Meta.SandboxFrame;
            if(tactical)
            {
                b.ViewerTurn.VisibleArenaTiles.Remove(2);
                b.ViewerTurn.BattleSightOnly=[2];
                v.Map.ExploredHexTiles[2].VisibilityState="Detected";
            }
            return v;
        }
        string Render(EmpireCompleteHumanView earlier,EmpireCompleteHumanView later,bool moving=false,bool impact=true)
        {
            var cmd=BuildCommand(earlier,moving,moving?1:null);
            var order=BuildTicket(earlier,cmd,impact);
            var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,order,earlier,later);
            return result.Feedback;
        }
        run("SR37-12 combat HP attaches to two visible cells without identifying an opponent or replacing the impact",()=>
        {
            foreach(bool tactical in new[]{true,false})
            foreach(bool moving in new[]{true,false}){
                var a=Frame(false,tactical,moving);var b=Frame(true,tactical,moving);
                string reply=Render(a,b,moving);
                Assert(reply.Contains("damage ratio for this attack was 0.3.") &&
                    reply.Contains("Visible HP at (2,0) was 80% at F330 and 50% at F340. The tile may hold a different unit."),
                    "Cell, time or qualification missing. "+reply);
                Assert(!Render(a,b,moving,false).Contains("Visible HP"),"HP alone replaced an event");
                b.Military.ActiveBattles[0].Report.Units[1].HealthRatio=.21f;
                string other=Render(a,b,moving);
                Assert(other.Contains("damage ratio for this attack was 0.3.") && other.Contains("21% at F340"),
                    "An interval change overwrote the amount in the processor receipt");
            }
        });
        run("SR37-12 visible HP retains both shortest decimal readings, frames and independent hit",()=>
        {
            foreach(bool tactical in new[]{false,true})
            foreach(bool moving in new[]{false,true})
            foreach(var (initial,final,damage,first,last,hit) in new[]{
                (0.8f,0.21f,0.3m,"80%","21%","0.3"),
                (1f,MathF.BitDecrement(1f),0.3m,"100%","99.999994%","0.3"),
                (MathF.BitDecrement(1f),1e-28f,0.3m,"99.999994%","1E-26%","0.3"),
                (1e-28f,0.5f,0m,"1E-26%","50%","0")})
            {
                var a=Frame(false,tactical,moving);var b=Frame(true,tactical,moving);
                a.Military.ActiveBattles[0].Report.Units[1].HealthRatio=initial;
                b.Military.ActiveBattles[0].Report.Units[1].HealthRatio=final;
                var cmd=BuildCommand(a,moving,moving?1:null);
                var ticket=BuildTicket(a,cmd,damage:damage);
                var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,a,b);
                string text=$"Visible HP at (2,0) was {first} at F330 and {last} at F340. The tile may hold a different unit.";
                Assert(result.Outcome==OrderOutcomeKind.Applied && result.Feedback.Contains(text,StringComparison.Ordinal) &&
                    result.Feedback.Split("Visible HP at ").Length==2 &&
                    result.Feedback.Contains($"damage ratio for this attack was {hit}. ",StringComparison.Ordinal),
                    "The displayed health endpoints or processor damage changed.");
            }
        });
        run("SR37-12 decimal underflow or loss at either visible cell withholds only the optional HP line",()=>
        {
            foreach(bool tactical in new[]{false,true})
            foreach(bool moving in new[]{false,true})
            foreach(bool first in new[]{false,true})
            foreach(float tiny in new[]{float.Epsilon,1.1e-28f})
            {
                var a=Frame(false,tactical,moving);var b=Frame(true,tactical,moving);
                (first?a:b).Military.ActiveBattles[0].Report.Units[1].HealthRatio=tiny;
                var cmd=BuildCommand(a,moving,moving?1:null);
                var ticket=BuildTicket(a,cmd,damage:first?0m:0.3m);
                var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,a,b);
                string amount=first?"0":"0.3";
                Assert(result.Outcome==OrderOutcomeKind.Applied &&
                    result.Feedback.Contains($"damage ratio for this attack was {amount}. ",StringComparison.Ordinal) &&
                    !result.Feedback.Contains("Visible HP") && !result.Feedback.Contains("The tile may hold a different unit."),
                    "A lossy reading became a public HP claim or displaced the native impact.");
            }
        });
        run("SR37 AC records a second own attack without inferring the target result",()=>
        {
            var a=Frame(false,false);var b=Frame(true,false);
            var active=a.Military.ActiveBattles[0].Report.Units[0];
            var later=b.Military.ActiveBattles[0].Report.Units[0];
            active.ViewerTurn.AttackCount=1;
            later.ViewerTurn.AttackCount=2;
            var cmd=BuildCommand(a,false,null);
            var ticket=BuildTicket(a,cmd,false);
            ticket.PostOrderResponseValue=1;
            var verdict=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,a,b);
            Assert(verdict.Outcome==OrderOutcomeKind.PendingOrUnverified &&
                verdict.Feedback.Contains("your unit 88 recorded 1 -> 2 attacks (F330 to F340)") &&
                verdict.Feedback.Contains("target outcome is unverified") &&
                verdict.Feedback.Contains("Do not resubmit automatically") &&
                !verdict.Feedback.Contains("Visible HP") && !verdict.Feedback.Contains("damage ratio"),
                "Missing or overstated attack evidence. "+verdict.Feedback);
            void NoCounts()
            {
                var v=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,a,b);
                Assert(v.Outcome!=OrderOutcomeKind.Applied && !v.Feedback.Contains("1 -> 2 attacks") &&
                    !v.Feedback.Contains("Visible HP"),"Weak evidence produced attack details.");
            }
            ticket.PostOrderResponseValue=null;NoCounts();
            ticket.PostOrderResponseValue=1;b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence;NoCounts();
            b.Meta.SeatObservationSequence=340;b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;NoCounts();
            b.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(340);
            later.ViewerTurn.AttackCount=3;NoCounts();
            later.ViewerTurn.AttackCount=2;later.ViewerTurn.IsTurnFinished=false;NoCounts();
        });
        run("SR37-12 HP is withheld for exchanged sight, ambiguous cells, phase changes and stale or private contacts",()=>
        {
            var a=Frame(false,true);
            foreach(Action<BattleCompleteState> change in new Action<BattleCompleteState>[] {
                b=>b.ViewerTurn.BattleSightOnly.Clear(),b=>b.ViewerTurn.BattleSightOnly.Add(2),
                b=>b.BattleUnits.Add(b.BattleUnits[1]),b=>b.BattleUnits[1].IsVisibleToViewer=false,
                b=>b.Report.Units.Add(b.Report.Units[1]),b=>b.Report.Units[1].HealthRatio=null,
                b=>b.Report.Units[1].HealthRatio=float.NaN,b=>b.Report.Units[1].HealthRatio=1.001f,
                b=>b.Report.Units[1].IsVisibleToViewer=false,b=>b.Report.Units[1].IsDead=true,
                b=>b.Report.Units[1].DefinitionName="Other",b=>b.Report.Units[1].UnitGuid=404,
                b=>b.Report.Units[1].BattleUnitGuid=405,b=>b.Report.Units[1].ArmyGuid=406,
                b=>b.Report.Units[1].ViewerTurn=new(),b=>b.IsFinished=true,b=>b.ArenaSize=0,
                b=>{b.CurrentRound=2;b.Report.RoundCount=2;},b=>b.ViewerTurn.CurrentTurn=1,
                b=>b.ViewerTurn.OwnContenderVerified=false,b=>b.BattleUnits[1].Column=1
            }){
                var b=Frame(true,true);change(b.Military.ActiveBattles[0]);
                Assert(!Render(a,b).Contains("Visible HP"),"Exposed a stale, incomplete or private row");
            }
            var fog=Frame(true,false);
            fog.Map.ExploredHexTiles[2].VisibilityState="Detected";
            Assert(!Render(a,fog).Contains("Visible HP"),"Strategic detection was confused with tactical sight");
        });
    }
}
