using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    // A query failure is local to its tool. Never hide cancellation, corrupt
    // evidence or an exception in a command, its recorder or its commit path.
    internal static async Task<ToolProcessOutcome> ExecuteQueryAsync(
        LlmToolCall call,ToolSpec spec,EmpireCompleteHumanView view,
        Func<Task<ToolProcessOutcome>> execute,CancellationToken ct)
    {
        if (!ParallelSafeReadOnlyTools.Contains(call.Name) ||
            !string.Equals(call.Name,spec.Name,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Expected an exact registered query.");
        ct.ThrowIfCancellationRequested();
        try
        {
            // Preserve the exact call identity for a local preview refusal, even in a parallel batch.
            var original=(call.Id,call.Name,call.ArgumentsJson);
            var result=await execute();
            ct.ThrowIfCancellationRequested();
            if (result.ErrorCode==LiveStrikePanel.PositionCode && original==(call.Id,call.Name,call.ArgumentsJson))
                return result.BindMissileCall(call,view);
            return result;
        }
        catch(Exception ex) when (!ct.IsCancellationRequested && QueryFailure(ex) is not null)
        {
            ct.ThrowIfCancellationRequested();
            string code=QueryFailure(ex)!;
            string hint=code=="ReadOnlyTimeout"
                ? "The read-only query timed out. No result is available."
                : "The read-only query failed. No result is available.";
            Console.Error.WriteLine(FormattableString.Invariant(
                $"[ReadOnlyQuery] T{view.Meta.Turn} E{view.Meta.EmpireIndex} F{view.Meta.SandboxFrame} {spec.Name} {code}"));
            return new(false,$"ERROR [{code}] {hint} Other calls have their own receipts. Do not repeat a completed order.",
                new(),view,code);
        }
    }

    private static string? QueryFailure(Exception e)=>e switch
    {
        TaskCanceledException or TimeoutException=>"ReadOnlyTimeout",
        HttpRequestException=>"ReadOnlyTransportFailure",
        JsonException or FormatException or OverflowException=>"ReadOnlyDataFailure",
        ArgumentException or KeyNotFoundException or IndexOutOfRangeException=>"ReadOnlyLookupFailure",
        ObjectDisposedException=>null,
        InvalidOperationException or NullReferenceException=>"ReadOnlyProjectionFailure",
        _=>null
    };
}
