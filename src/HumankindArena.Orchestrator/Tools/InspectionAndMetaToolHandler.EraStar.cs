using HumankindArena.CliHost;
using HumankindArena.Contracts;
using System.Globalization;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class InspectionAndMetaToolHandler
{
    // The public timeline prints era definitions, star rule names and RPN
    // references together. Only a unique exact rule can satisfy this lookup.
    internal static bool IsEraStarLookup(DefinitionInspectionRequestDto q) =>
        q.DefinitionType==DefinitionInspectionCodes.DefinitionTypeEra && RuleName(q.DefinitionName,"Fame_EraStar_") &&
        q.ChoiceName=="" && q.ContextCityId=="" && q.ContextArmyId=="" && q.ContextUnitId=="" &&
        q.ContextTileIndex==-1 && !q.DurationTurns.HasValue;

    private static async Task<string?> ReadEraStarAsync(ToolSessionContext ctx,EmpireCompleteHumanView view,
        DefinitionInspectionRequestDto q,CancellationToken ct)
    {
        if(!IsEraStarLookup(q) || view.Meta is not {} m || m.EmpireIndex!=ctx.EmpireIndex || m.Turn!=ctx.Turn ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) || view.UnavailableSections is not {Count:0} ||
            !PlayerViewBoundary.SupportsLiveOrders(m.BridgeVersion))return null;
        var rules=ctx.Bridge!=null?await ctx.Bridge.GetCachedMatchRulesAsync(m.GameId,ct):
            TryLoadOfflineMatchRules(view,ctx.OfflineSidecarDirectory);
        return ExplainStarSelection(view,ctx.EmpireIndex,ctx.Turn,q,rules);
    }

    internal static string? ExplainEraStar(EmpireCompleteHumanView view,int seat,int turn,DefinitionInspectionRequestDto q,
        MatchRulesSnapshotDto? rules)
    {
        if(!IsEraStarLookup(q) || seat<0 || turn<1 || view?.Meta is not {} m || seat!=m.EmpireIndex || turn!=m.Turn ||
            m.SandboxFrame<0 || view.UnavailableSections is not {Count:0} || !PlayerViewBoundary.SupportsLiveOrders(m.BridgeVersion) ||
            !IsOfflineMatchRulesPinned(view,rules) || rules?.TimelineAndEras?.EraStars is not {Count:>0} defs ||
            defs.Any(r=>r==null || string.IsNullOrWhiteSpace(r.DefinitionName) || MentionsFormula(r,q.DefinitionName)) ||
            HasFormulaKey(rules,q.DefinitionName) ||
            rules.TimelineAndEras.Eras?.Any(e=>e!=null && SameFormulaName(e.DefinitionName,q.DefinitionName))==true ||
            defs.Where(r=>r.DefinitionName.Equals(q.DefinitionName,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray()
                is not [var selected] || selected.DefinitionName!=q.DefinitionName ||
            selected.LevelsCount is not int total || total<1 || total>32 || selected.Levels?.Count!=total ||
            selected.Levels.Any(x=>x==null || !x.UseCustomDelta.HasValue) ||
            !selected.Levels.Select(x=>x.LevelIndex).SequenceEqual(Enumerable.Range(1,total)) ||
            selected.MaxFameRewardExact<0 || selected.GameplayOrientationFactor is float f && !float.IsFinite(f) ||
            !string.IsNullOrWhiteSpace(selected.GameplayOrientation) && !RuleName(selected.GameplayOrientation,"") ||
            !string.IsNullOrEmpty(selected.BaseRpnName) && !RuleName(selected.BaseRpnName,""))return null;
        string Amount(decimal? n)=>n?.ToString("G29",CultureInfo.InvariantCulture)??"unknown";
        var tiers=new List<string>();
        foreach(var level in selected.Levels){
            if(level.UseCustomDelta==true){
                if(level.CustomDeltaExact==null)return null;
                tiers.Add($"L{level.LevelIndex} delta {Amount(level.CustomDeltaExact)}");
            }else{
                if(level.CustomDeltaExact.HasValue || !RuleName(level.DeltaRpnName,""))return null;
                tiers.Add($"L{level.LevelIndex} formula {level.DeltaRpnName}");
            }
        }
        string rule=selected.EnableGameplayOrientationBonus switch{true=>"yes",false=>"no",_=>"unknown"};
        string factor=selected.GameplayOrientationFactor?.ToString("R",CultureInfo.InvariantCulture)??"unknown";
        string orientation=string.IsNullOrWhiteSpace(selected.GameplayOrientation)?"unknown":selected.GameplayOrientation;
        string basis=string.IsNullOrWhiteSpace(selected.BaseRpnName)?"unreported":selected.BaseRpnName;
        var lines=new List<string>{
            $"Era Star rule {selected.DefinitionName} [public rules T{turn} F{rules.SandboxFrame}]",
            $"Orientation {orientation} | Orientation bonus {rule} | Factor {factor} | MaxFame basis {Amount(selected.MaxFameRewardExact)}",
            $"Threshold base {basis} | "+string.Join(" | ",tiers),
            CurrentRulesPanel.StarBasisHelp
        };
        string actor=$"Player E{seat} T{turn} F{m.SandboxFrame}";
        var current=CurrentRulesPanel.ExactPlayerStar(view,selected);
        lines.Add(current==null?$"{actor} | No unique current progress entry for this exact star.":
            $"{actor} | "+CurrentRulesPanel.StarObservations(current,turn));
        lines.Add("For active objectives and rewards read view_panel(tab=\"cultures\",targetId=\"stars\").");
        return string.Join("\n",lines);
    }
}
