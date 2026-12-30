using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class InspectionAndMetaToolHandler
{
    private static bool RuleName(string? value,string prefix) =>
        value is {Length:>0 and <=96} && value.Length>prefix.Length && value.StartsWith(prefix,StringComparison.Ordinal) &&
        value.All(c=>char.IsAsciiLetterOrDigit(c) || c=='_');

    internal static bool IsStabilityBandLookup(DefinitionInspectionRequestDto q) =>
        q.DefinitionType==DefinitionInspectionCodes.DefinitionTypeStatus && q.ChoiceName=="" &&
        q.ContextUnitId=="" && q.ContextCityId=="" && q.ContextArmyId=="" &&
        q.ContextTileIndex==-1 && !q.DurationTurns.HasValue &&
        (RuleName(q.DefinitionName,"PublicOrderEffect_") || RuleName(q.DefinitionName,"EmpireStability_"));

    // Resolve only the exact public rule printed by this match's rules panel.
    // Never derive an active effect, target city or timer from the interval.
    private static async Task<string?> ReadStabilityBandAsync(ToolSessionContext ctx,EmpireCompleteHumanView view,
        DefinitionInspectionRequestDto q,CancellationToken ct)
    {
        if(!IsStabilityBandLookup(q) || view.Meta is not {} m || m.EmpireIndex!=ctx.EmpireIndex || m.Turn!=ctx.Turn ||
            !PlayerViewBoundary.SupportsLiveOrders(m.BridgeVersion))return null;
        var rules=ctx.Bridge!=null?await ctx.Bridge.GetCachedMatchRulesAsync(m.GameId,ct):
            TryLoadOfflineMatchRules(view,ctx.OfflineSidecarDirectory);
        return ExplainStabilityBand(view,ctx.EmpireIndex,ctx.Turn,q,rules);
    }

    internal static string? ExplainStabilityBand(EmpireCompleteHumanView view,int seat,int turn,DefinitionInspectionRequestDto q,
        MatchRulesSnapshotDto? rules)
    {
        if(!IsStabilityBandLookup(q) || view?.Meta is not {} m || seat<0 || seat!=m.EmpireIndex || turn<=0 || turn!=m.Turn ||
            m.SandboxFrame<0 || view.UnavailableSections is not {Count:0} || !PlayerViewBoundary.SupportsLiveOrders(m.BridgeVersion) ||
            !IsOfflineMatchRulesPinned(view,rules) || rules?.StabilityAndRevolution is not {} data)return null;
        bool city=q.DefinitionName.StartsWith("PublicOrderEffect_",StringComparison.Ordinal);
        var rows=city?data.SettlementPublicOrderBrackets:data.EmpireStabilityBrackets;
        if(rows==null || rows.Any(v=>v==null || string.IsNullOrWhiteSpace(v.DefinitionName)) ||
            rows.Where(x=>x.DefinitionName==q.DefinitionName).Take(2).ToArray() is not [var row] ||
            row.RangeMin is not int lo || row.RangeMax is not int hi || hi<=lo ||
            !PlayerRuleRanges.Known(row.RangeMinType) || !PlayerRuleRanges.Known(row.RangeMaxType) ||
            (city && !row.GenerateSettlementCrisis.HasValue) || row.DescriptorLines==null ||
            row.DescriptorLines.Any(x=>string.IsNullOrWhiteSpace(x) || x.Any(char.IsControl)))return null;
        string range=PlayerRuleRanges.Integer(lo,row.RangeMinType,hi,row.RangeMaxType);
        string label=city?"Settlement public order":"Empire stability";
        string crisis=city?(row.GenerateSettlementCrisis==true?" | Crisis=yes":" | Crisis=no"):"";
        string effects=row.DescriptorLines.Count>0?string.Join(" / ",row.DescriptorLines):"No modifier text reported.";
        return $"Public match rule [T{turn} E{seat} F{rules.SandboxFrame}] {label}\n"+
            $"{row.DefinitionName} {range}{crisis}\n{effects}\n"+
            "Square brackets include the limit. Parentheses exclude it. This rule has no status timer. "+
            "Check the current panel for the active effect. No order sent.";
    }
}
