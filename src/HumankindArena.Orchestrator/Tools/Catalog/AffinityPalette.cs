using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class TurnToolCatalog
{
    internal static object AffinityDefinition(ToolSpec template,EmpireCompleteHumanView v)
    {
        // Create a per-call schema. The catalog instance is shared by all players.
        var menu=v.EraAndCulture.AffinityTargets;
        if(menu!=null && AffinityChoices.Scoped(v))
        {
            string ability=menu.Ability,field=AffinityChoices.Param(ability);
            var ready=menu.Targets.Where(q=>HumankindArena.CliHost.CityModeCard.Ready(ability,q)).ToArray();
            var options=ready.Select(t=>t.TargetId).Order().Select(i=>i.ToString(CultureInfo.InvariantCulture)).ToArray();
            string hint=ability switch
            {
                AffinityChoices.Builder or AffinityChoices.Scientist =>
                    "Scope=city mode (max 1 active empire-wide). Ready active city toggles OFF when lock=0 and starts full post-off cooldown. City yield pairs show current modifiers within one frame. Unpreviewed switch rates include city output and empire net. Check the result after the order.",
                AffinityChoices.Expansionist =>
                    AnnexationHint(v,ready),
                AffinityChoices.Militarist =>
                    "Levy pop in selected own city; check cost & remaining pop first.",
                AffinityChoices.Farmer => "Attract pop to own city; check Influence cost.",
                AffinityChoices.Cultural => "Eligible own territory; shares cooldown across territories.",
                _ => "Use listed ability target."
            };
            if(options.Length!=0)
                return Make(template.Name,false,template.Cardinality,template.MaxCallsPerTurn,"","",hint,
                    new() {["ability"]=PropEnum("string","Culture ability.",[ability]),
                           [field]=PropEnum("string","Verified targets.",options)},
                    ["ability",field]).OpenAiDefinition;
            var statusParts = new List<string>(3);
            var activeRows = menu.Targets.Where(t => t != null && t.ToggledOn == true).ToList();
            if (activeRows.Count > 0)
            {
                statusParts.Add("active=" + string.Join(",", activeRows.Select(t =>
                    $"{t.TargetId}(rem={t.ActiveTurnsRemaining?.ToString(CultureInfo.InvariantCulture) ?? "?"}t,lock={t.MinActiveLockTurns?.ToString(CultureInfo.InvariantCulture) ?? "?"}t)")));
            }
            var cdRows = menu.Targets.Where(t => t != null && t.CooldownTurns > 0).ToList();
            if (cdRows.Count > 0)
            {
                statusParts.Add("cooldown=" + string.Join(",", cdRows.Select(t =>
                    $"{t.TargetId}({t.CooldownTurns!.Value.ToString(CultureInfo.InvariantCulture)}t)")));
            }
            var annexRows = menu.Targets.Where(t => t != null && t.TerritoryActionTurns.HasValue).ToList();
            if (annexRows.Count > 0)
            {
                statusParts.Add("annexDur=" + string.Join(",", annexRows.Select(t =>
                    $"{t.TargetId}({t.TerritoryActionTurns!.Value.ToString(CultureInfo.InvariantCulture)}t)")));
            }
            string blockedHint = statusParts.Count > 0
                ? $"{hint} No ready target now ({string.Join("; ", statusParts)})."
                : $"{hint} No ready target now; check view_panel(tab=\"cultures\").";
            return Make(template.Name,false,template.Cardinality,template.MaxCallsPerTurn,"","",blockedHint,
                new() {["ability"]=PropEnum("string","Culture ability.",[ability]),
                       [field]=Prop("string",$"Target ID ({field}).")},
                ["ability",field]).OpenAiDefinition;
        }
        string orientation = v?.EraAndCulture?.AffinityOrientation ?? string.Empty;
        if(v?.EraAndCulture?.PowerInvestor!=null && PowerInvestorRules.Scoped(v) &&
            orientation.Equals("Merchant",StringComparison.OrdinalIgnoreCase))
        {
            return Make(template.Name,false,template.Cardinality,template.MaxCallsPerTurn,"","",
                "Check Influence. Copy x,y from a ready develop_deposit row in view_panel(tab=\"cultures\",targetId=\"investments\"). "+HumankindArena.CliHost.InvestmentPanel.Recheck,
                new(){["ability"]=PropEnum("string","Merchant ability.",["merchant_power_investor"]),
                    ["x"]=Prop("integer","Deposit x."),["y"]=Prop("integer","Deposit y.")},
                ["ability","x","y"]).OpenAiDefinition;
        }
        // Fallback template narrowing: when AffinityOrientation is known, expose only the matching single ability.
        string fallbackAbility = orientation.Trim().Equals("Merchant", StringComparison.OrdinalIgnoreCase)
            ? "merchant_power_investor"
            : AffinityChoices.Current(orientation);
        if (!string.IsNullOrEmpty(fallbackAbility))
        {
            if (fallbackAbility == "merchant_power_investor")
            {
                return Make(template.Name,false,template.Cardinality,template.MaxCallsPerTurn,"","",
                    template.ShortDescription,
                    new(){["ability"]=PropEnum("string","Ability key.",[fallbackAbility]),
                        ["x"]=Prop("integer","Deposit x."),["y"]=Prop("integer","Deposit y.")},
                    ["ability","x","y"]).OpenAiDefinition;
            }
            string fallbackField = AffinityChoices.Param(fallbackAbility);
            string fieldDesc = fallbackField switch
            {
                "territoryId" => "Own territoryId (aesthete).",
                "armyId" => "Own armyId (expansionist).",
                _ => "Own cityId (agrarian/builder/scientist/militarist)."
            };
            return Make(template.Name,false,template.Cardinality,template.MaxCallsPerTurn,"","",
                template.ShortDescription,
                new(){["ability"]=PropEnum("string","Ability key.",[fallbackAbility]),
                    [fallbackField]=Prop("string",fieldDesc)},
                ["ability",fallbackField]).OpenAiDefinition;
        }
        return template.OpenAiDefinition;
    }

    private static string AnnexationHint(EmpireCompleteHumanView view,AffinityChoice[] ready)
    {
        if (view.Map?.HexTilesIncluded==true && ready.Length>0 && ready.All(t=>t.Annexing==true))
            return "Only cancellation is offered here. Do not repeat to continue. See view_panel(tab=cultures).";
        if (view.Map?.HexTilesIncluded==true && ready.Count(t=>t.Annexing==false)>1)
            return "Current tile. Recheck cultures after one start. Reusing an annexing army requests a stop.";
        return "Ready own army at current tile; active army toggles OFF (or army_upkeep cancel_annexation).";
    }

    internal static bool HasScopedAffinityMenu(EmpireCompleteHumanView v)
    {
        if (v?.EraAndCulture == null) return false;
        if (v.EraAndCulture.AffinityTargets != null && AffinityChoices.Scoped(v)) return true;
        string orientation = v.EraAndCulture.AffinityOrientation ?? string.Empty;
        return v.EraAndCulture.PowerInvestor != null && PowerInvestorRules.Scoped(v) &&
               orientation.Equals("Merchant", StringComparison.OrdinalIgnoreCase);
    }
}
