using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

// A civic's localized title belongs to the parent. The visible choice list
// supplies both the child title and the numeric argument accepted by the tool.
internal static class CivicInspectionLabel
{
    internal static string Describe(DefinitionInspectionDto dto,EmpireCompleteHumanView view)
    {
        if(dto is not {Succeeded:true,Source:DefinitionInspectionCodes.SourceEngine,
                DefinitionType:DefinitionInspectionCodes.DefinitionTypeCivic,FailureReason:"",
                ChoiceName:{Length:>0 and <=140},DefinitionName:{Length:>0 and <=140}} ||
            !string.IsNullOrEmpty(dto.ContextUnitId) || !string.IsNullOrEmpty(dto.ContextArmyId) ||
            !string.IsNullOrEmpty(dto.ContextCityId) || !string.IsNullOrEmpty(dto.ResolvedFromParticipationName) ||
            view.Meta is not {Turn:>0,EmpireIndex:>=0,SandboxFrame:>=0,WorldSeed:null,SeatObservationSequence:>0} m ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) || dto.SandboxFrame!=m.SandboxFrame ||
            !DefinitionInspectionSession.MatchesView(dto,view) || view.UnavailableSections is not {Count:0} ||
            view.CultureAndCivics?.Civics is not {} all || all.Any(c=>c==null) ||
            all.Where(c=>string.Equals(c.DefinitionName,dto.DefinitionName,StringComparison.OrdinalIgnoreCase))
                .Take(2).ToArray() is not [var parent] || parent.DefinitionName!=dto.DefinitionName ||
            parent.Choices is not {Count:>0} choices ||
            choices.Any(c=>c==null || c.ChoiceIndex<0 || string.IsNullOrWhiteSpace(c.Name)) ||
            choices.Select(c=>c.ChoiceIndex).Distinct().Count()!=choices.Count ||
            choices.Select(c=>c.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=choices.Count ||
            choices.Where(c=>c.Name==dto.ChoiceName).Take(2).ToArray() is not [var item])return "";
        string title=(dto.LocalizedName??"").Trim(),label=(item.LocalizedName??"").Trim();
        static bool Display(string x)=>x.Length is >0 and <=100 && x.All(c=>char.IsLetterOrDigit(c) ||
            c is ' ' or '-' or '&' or '’' or '\'' or ',' or '.' or '(' or ')' or '·');
        if(!Display(title) || !Display(label) || title!=parent.LocalizedName?.Trim() ||
            title==label || label==item.Name || title==parent.DefinitionName)return "";
        return FormattableString.Invariant($" | Civic title=`{title}` | Option=`{label}` | `choice={item.ChoiceIndex}` (identifier only)");
    }
}