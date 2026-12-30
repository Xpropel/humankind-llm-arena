using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class InspectionAndMetaToolHandler
{
    // Only this exact public constant can redirect a mistaken property lookup.
    // Never probe arbitrary property names or silently attach a different entity.
    internal static bool IsCampUnitRule(string? tab,string? target)
    {
        string id=(target??"").Trim();
        bool Is(string name)=>id.Equals(name,StringComparison.OrdinalIgnoreCase);
        return string.Equals(tab?.Trim(),"rules",StringComparison.OrdinalIgnoreCase)
            ? Is("camp_unit_cost") || Is("ArmySettleCampInstantUnitCost")
            : string.Equals(tab?.Trim(),"empire",StringComparison.OrdinalIgnoreCase) && Is("prop:ArmySettleCampInstantUnitCost");
    }

    private static async Task<ToolProcessOutcome> ReadCampRuleAsync(ToolSessionContext ctx,EmpireCompleteHumanView view,
        string? page,List<(GameActionCommandDto Cmd,GameActionResultDto Res)> audited,CancellationToken ct)
    {
        string key="rules:camp_unit_cost";
        if(view.Meta is not {} m || ctx.EmpireIndex!=m.EmpireIndex || ctx.Turn!=m.Turn ||
            m.EmpireIndex<0 || m.Turn<=0 || m.SandboxFrame<0 || string.IsNullOrWhiteSpace(m.GameId) ||
            string.IsNullOrWhiteSpace(m.LoadId) || view.UnavailableSections is not {Count:0})
            return new(false,"ERROR [CampRuleScope]: Refresh this player's current view.",audited,view,"CampRuleScope",key);
        var rules=ctx.Bridge!=null?await ctx.Bridge.GetCachedMatchRulesAsync(m.GameId,ct):
            TryLoadOfflineMatchRules(view,ctx.OfflineSidecarDirectory);
        if(ExplainCampRule(view,ctx.EmpireIndex,ctx.Turn,rules) is not {} text)
            return new(false,"ERROR [CampRuleUnavailable]: ArmySettleCampInstantUnitCost is a public match rule. "+
                "No current value was verified. See view_panel(tab=\"rules\", targetId=\"stability_revolution\"). "+
                "Check the formation and tile before attempting to settle.",audited,view,"CampRuleUnavailable",key);
        if(!PanelPages.ReadSelection(text,page,out var output,false))
            return new(false,output,audited,view,"InvalidPage",key);
        return new(true,output,audited,view,TargetKey:key);
    }

    internal static string? ExplainCampRule(EmpireCompleteHumanView view,int seat,int turn,MatchRulesSnapshotDto? rules)
    {
        if(view?.Meta is not {} m || seat<0 || seat!=m.EmpireIndex || turn<=0 || turn!=m.Turn ||
            m.SandboxFrame<0 || view.UnavailableSections is not {Count:0} || !IsOfflineMatchRulesPinned(view,rules) ||
            rules?.StabilityAndRevolution?.ArmySettleCampInstantUnitCost is not int cost || cost<0 || cost==int.MaxValue)
            return null;
        return $"Match rule ArmySettleCampInstantUnitCost={cost} unit(s) [T{turn} E{seat} F{rules.SandboxFrame}]. "+
            "The camp unit cost applies to a nomadic formation after Era 0. Other cases use the settlement resource cost. "+
            "Eligibility and the actual quote depend on the army and site. Inspect view_panel(tab=\"military\", "+
            "targetId=\"actions:army:<armyId>\") at the intended tile. This rules lookup issues no order.";
    }
}