using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class InspectionAndMetaToolHandler
{
    // The extra preview reads agreement effects. A cultural city mode
    // belongs to the cultures panel and is not a gameplay status definition.
    internal static string WrongAbilityPanel(EmpireCompleteHumanView view,int seat,int turn,string selection)
    {
        const string help="ERROR [WrongAbilityPanel] For a diplomatic agreement, use view_panel(tab=\"diplomacy\", targetId=\"ability_fx:<category>:<level|abilityName>\"). "+
            "For a culture ability, use view_panel(tab=\"cultures\"). No agreement or status lookup was run.";
        var pair=selection.Split(':',StringSplitOptions.TrimEntries);
        if(pair.Length!=2 || pair[0]!="ability_fx")return help;
        return help+ModeFromCulture(view,seat,turn,pair[1]);
    }

    internal static string ModeFromCulture(EmpireCompleteHumanView view,int seat,int turn,string ability)
    {
        if(ability is not (AffinityChoices.Builder or AffinityChoices.Scientist) ||
            view?.Meta is not {IsAlive:true,SandboxFrame:>=0,SeatObservationSequence:>0} m ||
            seat<0 || turn<1 || seat!=m.EmpireIndex || turn!=m.Turn || m.WorldSeed.HasValue ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            view.UnavailableSections?.Count!=0 || !CityControlVisibility.Safe(view) ||
            view.EraAndCulture?.AffinityTargets is not {} set || set.Ability!=ability ||
            !AffinityChoices.Scoped(view))return "";
        var list=AffinityChoicePanel.Render(view,6);
        if(string.IsNullOrWhiteSpace(list))return "";
        return $"\nCurrent culture ability T{turn} E{seat} F{m.SandboxFrame}. "+
            AffinityChoicePanel.Guide(view)+"\n"+list;
    }

    internal static bool UnknownEmpireSelector(string tab,string key)=>
        tab=="empire" && key.Trim().ToLowerInvariant() is not ("" or "summary" or "overview" or "index" or "full");
}