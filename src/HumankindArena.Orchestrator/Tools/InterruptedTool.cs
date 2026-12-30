using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

// Scoped to one player's sequential call. Under normal completion only the
// handler's bound outcomes are recorded. Cancelled I/O supplies no game ticket.
internal sealed partial class InterruptedTool : IDisposable
{
    private readonly ToolSessionContext ctx;
    private readonly ToolCallAuditLine line;
    private readonly int phase;
    private readonly string kind;
    private readonly List<(GameActionCommandDto Cmd,GameActionResultDto? Res)> seen=new();

    internal InterruptedTool(ToolSessionContext ctx,LlmToolCall call,int round,int phase,string kind,long? providerCallSequence=null)
    {
        this.ctx=ctx;
        this.phase=phase;
        this.kind=kind;
        if (ctx.InFlight!=null)throw new InvalidOperationException("Nested order scope.");
        if ((kind is "Interactive" or "WakeUp") && !(providerCallSequence is > 0))
            throw new ArgumentOutOfRangeException(nameof(providerCallSequence),
                "Model-issued tool scopes require a positive provider CallSequence.");
        line=new ToolCallAuditLine
        {
            Turn=ctx.Turn, EmpireIndex=ctx.EmpireIndex, Round=round,
            ProviderCallSequence=providerCallSequence, ToolCallId=call.Id,
            ToolName=call.Name??string.Empty, ArgumentsJson=call.ArgumentsJson??string.Empty
        };
        ctx.InFlight=this;
    }

    internal void Dispatched(GameActionCommandDto cmd)=>seen.Add((cmd,null));

    internal void Received(GameActionCommandDto cmd,GameActionResultDto result)
    {
        if (seen.Count==0 || !ReferenceEquals(seen[^1].Cmd,cmd) || seen[^1].Res!=null ||
            cmd.ActionId!=result.ActionId || cmd.ActionType!=result.ActionType)
            throw new InvalidDataException("Mismatched receipt in order scope.");
        seen[^1]=(cmd,result);
    }

    internal void Completed() => ctx.InFlight=null;

    public void Dispose()
    {
        if (!ReferenceEquals(ctx.InFlight,this))return;
        ctx.InFlight=null;
        if (seen.Count==0)return;
        var rows=new List<(GameActionCommandDto Cmd,GameActionResultDto Res)>();
        foreach(var pair in seen)
        {
            var result=pair.Res;
            if (result==null)
            {
                // Local record only. Never invent an engine response or failure flags.
                result=new() { ActionId=pair.Cmd.ActionId,ActionType=pair.Cmd.ActionType,
                    OutcomeKind=OrderOutcomeKind.PendingOrUnverified,
                    VerificationMessage="Interrupted dispatch. No bound game response available." };
            }
            else if (string.IsNullOrWhiteSpace(result.VerificationMessage) &&
                (result.Succeeded || result.IsTimeout || result.PostOrderResponse==null))
            {
                result.OutcomeKind=OrderOutcomeKind.PendingOrUnverified;
                result.VerificationMessage="Interrupted before player-side confirmation.";
            }
            rows.Add((pair.Cmd,result));
        }
        line.PendingVerification=rows.Any(x=>OrderAudit.Kind(x.Res)==OrderAudit.Pending);
        line.VerifiedActions=OrderAudit.VerifiedActions(rows.Select(x=>x.Res));
        line.ErrorCode="InterruptedDuringTool";
        line.StateDiffSummary="Interrupted. Check this seat and the order log before continuing.";
        ctx.Recorder.CommitTool(line,rows,phase,kind);
    }
}
