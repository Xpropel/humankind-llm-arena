using HumankindArena.CliHost;
using System.Text.Json;
namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunEndPhaseChecks(Action<string,Action> run)
    {
        run("SR37 end phase distinguishes a waiting notice from a blocker and separates wake-up from ready",()=>
        {
            var state=new EndTurnGateEvaluation{AllowedToEndTurn=true,DegradedWarnings=[
                new(){Category="ActiveBattle",ReferenceId="5225",IsAdvisoryOnly=true},
                new(){Category="ActiveBattle",ReferenceId="other",IsAdvisoryOnly=true}]};
            var decision=EndTurnGateRecord.Capture(state,true);
            var gate=new ToolCallAuditLine{IsEndTurnGate=true,Succeeded=true,GateDecision=decision};
            var json=JsonSerializer.Serialize(gate);
            Assert(decision is {Session:"WakeUp",Allowed:true,Blockers:0,AdvisoryCategories:["ActiveBattle"]} &&
                !json.Contains("5225") && !json.Contains("Degraded:") && !json.Contains("OrderEmpireReady") &&
                gate.GateBlockingCategories.Count==0 && EndTurnGateRecord.Capture(state,false).Session=="Interactive",
                "A note became a blocking condition or game receipt.");
            Assert(!JsonSerializer.Serialize(new ToolCallAuditLine()).Contains("GateDecision") &&
                JsonSerializer.Deserialize<ToolCallAuditLine>("{}")?.GateDecision==null,"Legacy evidence was synthesized.");
        });
        run("SR37 end phase does not certify blocked, inconsistent or degraded results",()=>
        {
            foreach(var state in new EndTurnGateEvaluation[]{
                new(){AllowedToEndTurn=false},
                new(){AllowedToEndTurn=true,DegradedSoftGatePass=true},
                new(){AllowedToEndTurn=true,BlockingItems=[new(){IsHardEngineLock=true,Category="DiplomaticProposal"}]},
                new(){AllowedToEndTurn=true,DegradedWarnings=[new(){IsHardEngineLock=true,IsAdvisoryOnly=true}]},
                new(){AllowedToEndTurn=true,DegradedWarnings=[new(){IsAdvisoryOnly=false}]}})
                Assert(!EndTurnGateRecord.Capture(state,false).Allowed,"Unexpected gate proof.");
        });
    }
}
