using HumankindArena.CliHost;
using System.Text.Json.Serialization;

namespace HumankindArena.Orchestrator;

public sealed partial class ToolCallAuditLine
{
    // Only successful end_turn gates use this field. Engine readiness
    // belongs to the independent BarrierRelease order and its reply.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public EndTurnGateRecord? GateDecision { get; set; }
}

public sealed record EndTurnGateRecord(int Schema,string Session,bool Allowed,int Blockers,string[] AdvisoryCategories)
{
    internal static EndTurnGateRecord Capture(EndTurnGateEvaluation result,bool wake)
    {
        ArgumentNullException.ThrowIfNull(result);
        var notes=result.DegradedWarnings.Where(x=>x is {IsAdvisoryOnly:true,IsHardEngineLock:false})
            .Select(x=>x.Category).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        bool clear=result.AllowedToEndTurn && result.BlockingItems.Count==0 && !result.DegradedSoftGatePass &&
            result.DegradedWarnings.All(x=>x is {IsAdvisoryOnly:true,IsHardEngineLock:false});
        return new(1,wake?"WakeUp":"Interactive",clear,result.BlockingItems.Count,notes);
    }
}
