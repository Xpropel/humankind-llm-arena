using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSR37WakeReceipts(Action<string,Action> run)
    {
        RunSkippedPanelCases(run);
        NonLethalTacticalImpact20Tests.RunWakeStrikeOnly(run);
        NonLethalTacticalImpact20Tests.RunWakeStrikeLossOnly(run);
        NonLethalTacticalImpact20Tests.RunWakeTactic313(run);
        static EmpireCompleteHumanView State(int frame,int actor,int round,int counter)
        {
            var v=TacticalView(2);v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.Turn=93;
            v.Meta.IsAlive=true;v.Meta.SandboxFrame=frame;
            var b=v.Military.ActiveBattles.Single();b.BattleGuid=5064;b.CurrentRound=round;b.MaximumRoundCount=12;
            b.EmpirePlayingIndex=actor;b.ViewerTurn.CurrentTurn=1;b.ViewerTurn.OwnContenderVerified=true;
            b.ViewerTurn.OwnGroupRole=b.ViewerTurn.ViewerRole="Attacker";b.ViewerTurn.RequireManualBattles=true;
            b.Report.OwnEndRoundCount=counter;b.Report.RoundCount=round;b.Report.SimulationBattleState=b.BattleState;
            return v;
        }
        const string key="101112131415161718191a1b1c1d1e1f";
        run("SR37-12 a reply transfers control with or without a change in the round number",()=>
        {
            var b=State(398,2,5,2);var f=State(404,3,5,3);
            var q=TacticalRules.Select(b,5064,0,-1,TacticalRules.EndRound)!;
            Assert(q!=null,"Missing selection.");
            var cmd=new GameActionCommandDto{ActionId="private-selection",ActionType="battle_tactical",Parameters=TacticalGuard.Bind(q!,TacticalRules.EndRound)};
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="OrderBattleEndRound",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                OutcomeKind=OrderOutcomeKind.Applied,ObservedEndRound=q};
            RoundExitReceipt? Read(string? id=key)=>SimulationOrderToolHandler.WakeEndRound(id,2,93,b,new(true,"private-log",[(cmd,ticket)],f));
            var valid=Read();
            Assert(valid!=null && valid.SourceReceipt==key && !valid.HistoricalLine.Contains(key) && valid.HistoricalLine=="[Earlier battle result T93 E2 F404] battleId=5064 end_round confirmed for battleTurn=1 round=5. Observed phase=ContenderRound battleTurn=1 round=5. Historical only. Check the current controls before acting.",
                "The handoff must identify the original round and the observed one.");
            f=State(404,3,6,3);
            Assert(Read()?.SeenRound==6 && Read("")==null && Read("forged")==null,"Invalid link or incorrect observed clock.");
            f=State(404,2,5,3);Assert(Read()==null,"No transfer.");
            f=State(404,3,5,2);Assert(Read()==null,"No counter increase.");
            f=State(404,3,5,4);Assert(Read()==null,"Two events credited to one command.");
            f=State(404,3,5,3);ticket.PostOrderResponseValue=null;
            Assert(Read()==null,"Absent native acknowledgement.");
            ticket.PostOrderResponseValue=1;ticket.ObservedEndRound=null;
            Assert(Read()==null,"Missing observed selection.");
            ticket.ObservedEndRound=q;f.Meta.LoadId="foreign";Assert(Read()==null,"Load mismatch.");
            f=State(404,3,5,3);ticket.ActionId="wrong";Assert(Read()==null,"Wrong action identity.");
        });
        run("SR37-12 handoff receipt is scoped to one player, one load and the next eligible request",()=>
        {
            var v=State(411,2,6,3);var box=new RoundExitHistory();
            var first=new RoundExitReceipt(v.Meta.GameId,v.Meta.LoadId,2,93,404,5064,1,5,1,5,"ContenderRound");
            box.Keep(first);
            Assert(box.For(v,2,93)==first && box.For(v,0,93)==null && box.For(v,2,94)==null,"Bad handoff seat or turn.");
            v.Meta.LoadId="other";Assert(box.For(v,2,93)==null,"Old load.");
            v.Meta.LoadId=first.Load;v.Meta.SandboxFrame=398;
            Assert(box.For(v,2,93)==null,"Future observation.");
            v.Meta.SandboxFrame=450;v.Meta.Turn=95;Assert(box.For(v,2,95)==null,"Old observation.");
            v.Meta.Turn=94;Assert(box.For(v,2,94)==first,"No next-turn handoff.");
            var newer=first with{Turn=94,Frame=449};box.Keep(newer);box.Keep(first);box.Delivered(first);
            Assert(box.For(v,2,94)==newer,"An old acknowledgement cleared a later receipt.");
            box.Delivered(newer);Assert(box.For(v,2,94)==null,"Duplicate delivery.");
        });
    }
}
