using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

internal static partial class DefinitionInspectFormatter
{
    internal static (string ErrorCode,string Text) FormatFailure(DefinitionInspectionDto dto,
        EmpireCompleteHumanView? view=null)=>FormatFailureCore(dto,view,false);

    private const string CatchUpDirections=
        "Catch-Up is a read-only rule label. Open view_panel(tab=\"rules\",targetId=\"eras_stars\"). "+
        "Use a formula search only if the Catch-Up row gives one. "+
        "Check your progress in view_panel(tab=\"cultures\",targetId=\"stars\").";

    // Help only after an actual failed, bound card read. Preserve the engine
    // message, rejection code and read-only marker. Do not guess a formula key.
    internal static (string ErrorCode,string Text) FormatFailureForInput(DefinitionInspectionRequestDto request,
        DefinitionInspectionDto inspection,EmpireCompleteHumanView view)
    {
        bool label=request.DefinitionName=="Fame_EraStar_Catchup" &&
            InspectionAndMetaToolHandler.IsEraStarLookup(request) &&
            inspection is {Succeeded:false,CacheHit:false,FailureReason:DefinitionInspectionCodes.FailureReasonDefinitionNotFound} &&
            inspection.DefinitionName==request.DefinitionName &&
            !(inspection.Message??"").StartsWith("AmbiguousDefinition",StringComparison.Ordinal) &&
            DefinitionInspectionSession.MatchesRequest(request,inspection,view) &&
            ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20);
        var (code,text)=FormatFailureCore(inspection,view,label,request);
        if(label)return (code,text);
        text+=ConstructionLookupHint.For(request,inspection,view,code);
        text+=PlayerLookupRecovery.Hint(request,inspection,view,code);
        return (code,text);
    }
}
