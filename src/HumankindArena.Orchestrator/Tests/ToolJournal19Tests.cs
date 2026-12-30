using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void ToolJournal19Tests(Action<string,Action> Run)
    {
        Manifest11Tests(Run);
        Run("19 cancelling a queue between receipts preserves verified members and marks missing effects unresolved", () =>
        {
            var dir=Directory.CreateTempSubdirectory("partial19-");
            try
            {
                var config=new ArenaMatchConfig { RunsOutputDirectory=dir.FullName,RequireModelDecisions=false };
                var log=new MatchTelemetryRecorder(config);
                var ctx=new ToolSessionContext(5,2,config,null!,new ManualRepository(),log);
                var call=new LlmToolCall { Name="edit_research_queue",Id="test" };
                var first=new GameActionCommandDto { ActionId="first",ActionType="enqueue_technology" };
                var second=new GameActionCommandDto { ActionId="next",ActionType=first.ActionType };
                foreach (bool received in new[] {true,false})
                {
                    try
                    {
                        using var scope=new InterruptedTool(ctx,call,4,1,"Interactive",7L);
                        scope.Dispatched(first);
                        scope.Received(first,new(){ ActionId=first.ActionId,ActionType=first.ActionType,Succeeded=true,
                            OrderResponse="Valid",PostOrderResponse="Valid",VerificationMessage="Confirmed in later frame.",
                            OutcomeKind=OrderOutcomeKind.Applied });
                        scope.Dispatched(second);
                        if (received)
                            scope.Received(second,new(){ ActionId=second.ActionId,ActionType=second.ActionType,
                                Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid" });
                        throw new OperationCanceledException();
                    }
                    catch(OperationCanceledException) { }
                }
                using(var ignored=new InterruptedTool(ctx,call,5,1,"Interactive",8L)) { ignored.Completed(); }
                using(var opScope=new InterruptedTool(ctx,call,1,1,"Operator")) { opScope.Completed(); }
                foreach (long? badSeq in new long?[] { null, 0L })
                {
                    bool rejected=false;
                    try { using var bad=new InterruptedTool(ctx,call,6,1,"Interactive",badSeq); }
                    catch(ArgumentOutOfRangeException) { rejected=true; }
                    Assert(rejected,"Interactive InterruptedTool must reject missing/non-positive ProviderCallSequence.");
                }
                var rows=File.ReadLines(Path.Combine(log.RunDirectory,"action_audit.jsonl"))
                    .Select(s=>JsonSerializer.Deserialize<ActionAuditLine>(s)!).ToList();
                var toolRows=File.ReadLines(Path.Combine(log.RunDirectory,"tool_calls.jsonl"))
                    .Select(s=>JsonSerializer.Deserialize<ToolCallAuditLine>(s)!).ToList();
                Assert(ctx.InFlight==null && rows.Count==4 && rows.Count(r=>r.Outcome==OrderAudit.Applied)==2 &&
                    rows[1].Outcome==OrderAudit.Pending && rows[1].PostOrderResponse=="Valid" &&
                    rows[3].Outcome==OrderAudit.Pending && rows[3].PostOrderResponse==null && rows[3].OrderResponse=="" &&
                    toolRows.Count==2 && toolRows.All(t=>t.ProviderCallSequence==7L),
                    "Lost observed effects, lost ProviderCallSequence, or invented an interrupted ticket.");
            }
            finally { dir.Delete(true); }
        });

        Run("19 completed tools survive cancellation before end_turn and reuse of provider call ids", () =>
        {
            var dir = Directory.CreateTempSubdirectory("audit19-");
            try
            {
                var log = new MatchTelemetryRecorder(new ArenaMatchConfig {
                    RunsOutputDirectory=dir.FullName, RequireModelDecisions=false });
                string P(string file) => Path.Combine(log.RunDirectory,file);
                void Commit(int seat, int phase, bool applied)
                {
                    var row = new ToolCallAuditLine { Turn=356, Round=16, EmpireIndex=seat, ToolCallId="same",
                        ToolName="battle_tactical", VerifiedActions=applied ? 1 : 0, PendingVerification=!applied };
                    var cmd = new GameActionCommandDto { ActionId="a", ActionType="battle_tactical" };
                    var result = new GameActionResultDto { ActionId="a", ActionType=cmd.ActionType, Succeeded=true,
                        OutcomeKind=applied ? OrderOutcomeKind.Applied : OrderOutcomeKind.PendingOrUnverified };
                    log.CommitTool(row,new[] { (cmd,result) },phase,phase==1?"Interactive":"WakeUp");
                }
                Commit(1,1,true);
                using var stop = new CancellationTokenSource();
                stop.Cancel();
                try { stop.Token.ThrowIfCancellationRequested(); }
                catch (OperationCanceledException) { }
                MatchManifestRecord Saved() => JsonSerializer.Deserialize<MatchManifestRecord>(File.ReadAllText(P("match_manifest.json")))!;
                Assert(Saved().AppliedOrders==1 && Saved().TotalToolCalls==1 && File.ReadLines(P("action_audit.jsonl")).Count()==1,
                    "A completed receipt was deferred to the end of the round.");
                Parallel.For(0,4,seat=> { Commit(seat,1,false); Commit(seat,2,true); });
                var tools = File.ReadLines(P("tool_calls.jsonl")).Select(s=>JsonSerializer.Deserialize<ToolCallAuditLine>(s)!).ToArray();
                var orders = File.ReadLines(P("action_audit.jsonl")).Select(s=>JsonSerializer.Deserialize<ActionAuditLine>(s)!).ToArray();
                Assert(tools.Length==9 && orders.Length==9 && Saved().AppliedOrders==5 && Saved().PendingOrders==4 &&
                    Saved().TotalCommandsExecuted==9 && Saved().TotalToolCalls==9 && orders.Count(x=>x.PhaseKind=="WakeUp")==4 &&
                    orders.Select(x=>x.ReceiptId).Distinct().Count()==9 &&
                    Directory.EnumerateFiles(log.RunDirectory,"execution_subphase_*.json",SearchOption.AllDirectories).Count()==9 &&
                    !Directory.EnumerateFiles(log.RunDirectory,"*.tmp",SearchOption.AllDirectories).Any(),
                    "Per-tool ledger was overwritten or manifest checkpoint was stale.");
                foreach(var row in tools)
                    Assert(row.OrderRows==1 && !string.IsNullOrEmpty(row.ReceiptId) && orders.Count(o=>o.ReceiptId==row.ReceiptId &&
                        o.ToolCallId==row.ToolCallId && o.EmpireIndex==row.EmpireIndex &&
                        (o.Outcome==OrderAudit.Pending)==row.PendingVerification)==1,"Receipt linkage crossed seats.");
            }
            finally { dir.Delete(true); }
        });
    }
}
