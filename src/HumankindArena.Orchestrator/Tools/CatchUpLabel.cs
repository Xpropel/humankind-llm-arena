using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

internal static partial class DefinitionInspectFormatter
{
    internal static (string ErrorCode,string Text) FormatFailure(DefinitionInspectionDto dto,
        EmpireCompleteHumanView? view=null)=>FormatFailureCore(dto,view,null);

    private const string CatchUpDirections=
        "Catch-Up is a read-only rule label. Open view_panel(tab=\"rules\",targetId=\"eras_stars\"). "+
        "Use a formula search only if the Catch-Up row gives one. "+
        "Check your progress in view_panel(tab=\"cultures\",targetId=\"stars\").";

    // Help only after an actual failed, bound card read. Preserve the engine
    // message, rejection code and read-only marker. Do not guess a formula key.
    internal static (string ErrorCode,string Text) FormatFailureForInput(DefinitionInspectionRequestDto request,
        DefinitionInspectionDto inspection,EmpireCompleteHumanView view,Dictionary<string,string>? input=null)
    {
        bool label=request.DefinitionName=="Fame_EraStar_Catchup" &&
            InspectionAndMetaToolHandler.IsEraStarLookup(request) &&
            inspection is {Succeeded:false,CacheHit:false,FailureReason:DefinitionInspectionCodes.FailureReasonDefinitionNotFound} &&
            inspection.DefinitionName==request.DefinitionName &&
            !(inspection.Message??"").StartsWith("AmbiguousDefinition",StringComparison.Ordinal) &&
            DefinitionInspectionSession.MatchesRequest(request,inspection,view) &&
            ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20);
        string? direction=label ? CatchUpDirections : TreasuryMiss(request,inspection,view,input) ? TreasuryDirections : null;
        var (code,text)=FormatFailureCore(inspection,view,direction,request);
        if(direction!=null)return (code,text);
        text+=ConstructionLookupHint.For(request,inspection,view,code);
        text+=PlayerLookupRecovery.Hint(request,inspection,view,code);
        return (code,text);
    }

    private const string TreasuryDirections=
        "`"+TreasuryReading.Effect+"` is a treasury effect with no independent status duration. "+
        "See `view_panel(tab=\"rules\",targetId=\"stability_revolution\")` for the turn-end rule and "+
        "`view_panel(tab=\"economy\")` for your balance.";

    // Check the original input as well as the resolved name. Aliases, translated
    // labels and duration requests must keep their original lookup guidance.
    private static bool TreasuryMiss(DefinitionInspectionRequestDto request,DefinitionInspectionDto reply,
        EmpireCompleteHumanView view,Dictionary<string,string>? input) =>
        request.DefinitionType==DefinitionInspectionCodes.DefinitionTypeStatus &&
        request.DefinitionName is ("Status_City_Bankruptcy" or "Status_Bankruptcy" or "Status_Empire_Bankruptcy") &&
        input!=null && input.Count==(request.MaxLines.HasValue?3:2) &&
        input.Keys.All(k=>k is "definitionType" or "definitionName" or "maxLines") &&
        input.GetValueOrDefault("definitionType")==request.DefinitionType &&
        input.GetValueOrDefault("definitionName")==request.DefinitionName &&
        (request.MaxLines==null || request.MaxLines is int limit && limit is >=1 and <=500 &&
            input.GetValueOrDefault("maxLines")==limit.ToString(System.Globalization.CultureInfo.InvariantCulture)) &&
        request.ContextTileIndex==-1 && request.ContextCityId=="" && request.ContextArmyId=="" &&
        request.ContextUnitId=="" && request.ChoiceName=="" && request.DurationTurns==null &&
        reply is {Succeeded:false,CacheHit:false,FailureReason:DefinitionInspectionCodes.FailureReasonDefinitionNotFound} &&
        reply.DefinitionName==request.DefinitionName && string.IsNullOrEmpty(reply.ChoiceName) &&
        !(reply.Message??"").StartsWith("AmbiguousDefinition",StringComparison.Ordinal) &&
        view?.Meta is {IsAlive:true,WorldSeed:null} && view.UnavailableSections is {Count:0} &&
        ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) &&
        DefinitionInspectionSession.MatchesRequest(request,reply,view);
}
