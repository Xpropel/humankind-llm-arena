using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class InspectionAndMetaToolHandler
{
    // Explicit choice names, category:level requests and other definition
    // types continue through the ordinary definition inspector unchanged.
    internal static async Task<ToolProcessOutcome?> InspectPendingAgreementAsync(
        DefinitionInspectionRequestDto q,EmpireCompleteHumanView view,string target,
        Func<int,DefinitionInspectionRequestDto,CancellationToken,Task<DefinitionInspectionDto?>>? inspect,CancellationToken ct)
    {
        if(q.DefinitionType!=DefinitionInspectionCodes.DefinitionTypeAgreement ||
            !PendingAgreementLevel.IsCategory(q.DefinitionName) || q.ChoiceName!="" ||
            q.ContextCityId!="" || q.ContextArmyId!="" || q.ContextUnitId!="" ||
            q.ContextTileIndex!=-1 || q.DurationTurns.HasValue || view?.Meta is not {} m ||
            view.Diplomacy?.MajorRelations is not {Count:>0} rows || rows.Any(r=>r==null))return null;
        var originalGame=m.GameId;
        var originalLoad=m.LoadId;
        var category=q.DefinitionName;
        bool Incoming(MajorDiplomaticRelationDto r)=>r.PendingAgreementProposition is {} p &&
            (string.Equals(p.Status?.Trim(),"Proposed",StringComparison.OrdinalIgnoreCase) ||
             string.Equals(p.Status?.Trim(),"Countered",StringComparison.OrdinalIgnoreCase)) &&
            string.Equals(p.Category?.Trim(),category,StringComparison.OrdinalIgnoreCase) && p.SignerEmpireIndex==m.EmpireIndex;
        var candidates=rows.Where(Incoming).Take(2).ToArray();
        if(candidates.Length==0)return null;
        if(candidates is not [var one] || PendingAgreementLevel.Read(view,one) is not {} level)
            return new(false,"ERROR [AgreementLevelRequired]: Supply the exact category and choiceName for the level. "+
                "Read the proposal and the signing preview for the intended peer. No order was sent.",[],view,"AgreementLevelRequired",target);
        bool StillActive()=>view.Meta?.GameId==originalGame && view.Meta?.LoadId==originalLoad &&
            PendingAgreementLevel.Read(view,one)==level && view.Diplomacy.MajorRelations.Count(Incoming)==1;
        bool SameGroup(DefinitionInspectionDto card)=>card.Groups is [{Context:"DiplomaticAbility"} group] &&
            group.Label==$"Agreement / Diplomatic ability: {level.Category}:{level.Offered}" &&
            group.EngineSource is ("DiplomaticAgreementHelper.GetAbilityFor + DiplomaticAbilityUIMapper" or
                "DiplomaticAgreementHelper.GetAbilityFor + DiplomaticAbilityHelper.FlagToCheck + GetUnlockEmpireBonusEffects") &&
            group.Notes!=null && group.Notes.Where(n=>n?.StartsWith("DiplomaticAbilityFlags=",StringComparison.Ordinal)==true)
                .Distinct(StringComparer.Ordinal).Take(2).Count()<=1;
        var req=new DefinitionInspectionRequestDto{DefinitionType=q.DefinitionType,DefinitionName=level.Category,
            ChoiceName=level.Offered,MaxLines=q.MaxLines};
        string intro=$"E{level.Viewer} T{level.Turn} F{level.Frame} | {level.Status} with E{level.Peer}, proposal T{level.Proposed}. "+
            level.Instructions()+"\n";
        var result=inspect==null?null:await inspect(level.Viewer,req,ct);
        if(result==null || !StillActive() || req.DefinitionType!=DefinitionInspectionCodes.DefinitionTypeAgreement ||
            req.DefinitionName!=level.Category || req.ChoiceName!=level.Offered || req.DurationTurns.HasValue ||
            req.ContextTileIndex!=-1 || req.ContextUnitId!="" || req.ContextArmyId!="" || req.ContextCityId!="" ||
            !DefinitionInspectionSession.MatchesRequest(req,result,view) ||
            result.DefinitionName!=level.Category || result.Succeeded && (result.ChoiceName!=level.Offered ||
                !string.IsNullOrEmpty(result.FailureReason) || result.EffectiveDurationTurns.HasValue || !SameGroup(result)))
            return new(false,"ERROR [DefinitionInspectUnavailable]: The proposed effect card could not be verified. "+
                "No order was sent.\n"+(StillActive()?intro:""),[],view,"DefinitionInspectUnavailable",target);
        if(!result.Succeeded){
            var (code,failure)=DefinitionInspectFormatter.FormatFailure(result,view);
            return new(false,failure+"\n"+intro,[],view,code,target);
        }
        return new(true,intro+DefinitionInspectFormatter.FormatResult(result,view,includeDiagnostics:false),
            [],view,TargetKey:target);
    }
}
