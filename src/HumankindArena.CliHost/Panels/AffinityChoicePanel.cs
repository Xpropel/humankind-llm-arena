using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class AffinityChoicePanel
{
    public static int ResolveTargetLimit(PromptBudgetPolicy? policy,int legacyLimit) =>
        policy?.IsHighCapacity==true ? int.MaxValue : legacyLimit;

    public static string OverviewForPolicy(EmpireCompleteHumanView v,PromptBudgetPolicy? policy,int legacyLimit) =>
        Overview(v,ResolveTargetLimit(policy,legacyLimit));

    public static string RenderForPolicy(EmpireCompleteHumanView view,PromptBudgetPolicy? policy,int legacyLimit) =>
        Render(view,ResolveTargetLimit(policy,legacyLimit));

    public static string Overview(EmpireCompleteHumanView v,int limit)
    {
        if (v.EraAndCulture.AffinityTargets!=null)return Render(v,limit);
        if (v.EraAndCulture.AffinityOrientation?.Equals("Merchant",StringComparison.OrdinalIgnoreCase)==true)
            return InvestmentPanel.Summary(v);
        return string.IsNullOrEmpty(AffinityChoices.Current(v.EraAndCulture.AffinityOrientation))
            ? "" : "No target information reported for this ability.";
    }

    public static string Guide(EmpireCompleteHumanView v)
    {
        if (AffinityChoices.Scoped(v))
        {
            var set=v.EraAndCulture.AffinityTargets;
            string hint=set.Ability switch
            {
                AffinityChoices.Builder or AffinityChoices.Scientist=>
                    $"Scope: city mode ({(set.Ability==AffinityChoices.Builder?"IndustryMode — diverts Science and Money toward Industry":"ScienceMode — diverts Industry and Money toward Science")}), max 1 city empire-wide. Selecting a ready active city toggles it OFF once MinActiveLockTurns=0 and starts the full CooldownDuration afterward (not concurrently). Timers and readiness are current. Each city comparison is a single frame, before and after existing modifiers. Unpreviewed switch effects include the new city yield and empire income. Check the receipt for actual changes.",
                AffinityChoices.Expansionist=>"Check expansionist_annex on the current tile. Selecting an army already annexing stops that operation. "+
                    "StealTerritory needs a different LiveVisible tile. Move onto a visible foreign territory center to unlock duration preview (`TerritoryActionTurns`).",
                AffinityChoices.Cultural=>"Territories are alternatives. The cooldown belongs to your empire and applies across these targets.",
                AffinityChoices.Farmer=>"Cities are alternatives (single use per cooldown; shared empire cooldown applies across remaining cities). Check each target's live price and cooldown.",
                _=>"Use the price and availability shown for each listed target."
            };
            return $"Ability `{set.Ability}`, target `{AffinityChoices.Param(set.Ability)}`. {hint} See `view_panel(tab=\"cultures\")`.";
        }
        if (v.EraAndCulture.AffinityOrientation?.Equals("Merchant",StringComparison.OrdinalIgnoreCase)==true)
            return "Power Investor uses x and y. Inspect `view_panel(tab=\"cultures\",targetId=\"investments\")`.";
        return "";
    }

    public static string Describe(EmpireCompleteHumanView v,AffinityChoice q)
    {
        var set=v.EraAndCulture.AffinityTargets;
        if(!AffinityChoices.Scoped(v)||!set.Targets.Contains(q))return "current target unavailable";
        var parts=new List<string>{$"{AffinityChoices.Param(set.Ability)}={q.TargetId}"};
        bool ok=CityModeCard.Ready(set.Ability,q);
        parts.Add(ok?q.Annexing==true?"ready to stop":q.ToggledOn==true?"ready to switch off":"ready":
            q.FailureFlags is {Length:>0} flag && flag!="None"?flag:
            CityModeCard.Unknown(set.Ability,q)?"mode unknown, refresh before switching":
            string.IsNullOrEmpty(q.FailureFlags)?"unverified":
            q.CityOrderValid==false?"native city order unavailable":
            q.ToggledOn==true && q.MinActiveLockTurns==null || q.ToggledOn!=true && q.CooldownTurns==null
                ?"timer unknown":"unavailable");
        string Amount(decimal value)=>value.ToString("G29",CultureInfo.InvariantCulture);
        if(set.Ability==AffinityChoices.Expansionist)
        {
            var own=v.Military.OwnArmies.First(x=>x.ArmyGuid==q.TargetId);
            parts.Add($"at ({own.Column},{own.Row})");
            if(q.Annexing==true)
                parts.Add(ArmyActionTime.OwnAnnexation(v,own) is { } pin
                    ? $"in progress, {pin.Display}" : "in progress, timer unavailable");
            else if(q.TerritoryActionTurns is int turns)parts.Add($"duration {turns}t");
        }
        if(set.Ability==AffinityChoices.Farmer && q.PopulationGain is int gain)
            parts.Add($"migration gain +{gain} Population");
        if(q.PopulationCost is decimal pop)
        {
            string price=set.Ability==AffinityChoices.Militarist
                ? "one-shot levy costs "+Amount(pop)+" Population"
                : "costs "+Amount(pop)+" Population";
            var city=set.Ability==AffinityChoices.Militarist?v.Settlements.Find(t=>t.SettlementGuid==q.TargetId):null;
            if(city!=null && CityReadings.Population(city) is decimal current && current>=0)
            {
                price+=" (city now "+Amount(current);
                price+=current<pop?", short by "+Amount(pop-current)+")":
                    current==pop && pop>0?", after cost 0, would leave no population)":
                    " -> "+Amount(current-pop)+" remaining)";
            }
            parts.Add(price);
        }
        else if(set.Ability==AffinityChoices.Militarist)
        {
            parts.Add("one-shot levy Population cost unknown (do not assume free)");
        }
        if(q.InfluenceCost is decimal influence)parts.Add(Amount(influence)+" Influence");
        if(q.MoneyCost is decimal money)parts.Add(Amount(money)+" Money");
        if(set.Ability==AffinityChoices.Cultural && CulturalActionGuide.Tooltip(v,q) is {Length:>0} projected)
            parts.Add(projected);
        if(q.ToggledOn==true)
        {
            parts.Add("active");
            if(q.ActiveTurnsRemaining is int remaining)parts.Add($"expires in {remaining}t");
            if(q.MinActiveLockTurns is int minimum)parts.Add($"locked {minimum}t" + (minimum > 0 ? " (cannot toggle off while locked)" : string.Empty));
            if(q.CooldownDuration is int cooldown)parts.Add($"after switch-off {cooldown}t cooldown");
        }
        else
        {
            if(q.CooldownTurns>0)parts.Add($"cooldown {q.CooldownTurns}t");
            if(q.ToggledOn==false)
            {
                if(q.ActiveDurationMinimum is int minimum)parts.Add($"minimum {minimum}t");
                if(q.ActiveDurationMaximum is int expiry)parts.Add($"maximum {expiry}t");
                if(q.CooldownDuration is int cd)parts.Add($"after switch-off {cd}t cooldown");
            }
        }
        if(!CityModeCard.Append(v,q,parts))return "current target unavailable";
        return string.Join(" / ",parts);
    }

    public static string Render(EmpireCompleteHumanView view,int limit)
    {
        if(!AffinityChoices.Scoped(view))return "Target information unavailable";
        var x=view.EraAndCulture.AffinityTargets;
        var all=x.Targets.OrderByDescending(q=>CityModeCard.Ready(x.Ability,q)).ThenByDescending(q=>q.ToggledOn==true)
            .ThenBy(q=>q.TargetId).ToList();
        bool unbounded=limit==int.MaxValue;
        int cappedLimit=limit<0?0:limit;
        IEnumerable<AffinityChoice> chosenRows=unbounded?all:all.Take(cappedLimit);
        var rows=chosenRows.Select(q=>Describe(view,q));
        var more=!unbounded && all.Count>cappedLimit?$" | {all.Count-cappedLimit} more in view_panel(tab=cultures)":"";
        string label=x.Ability==AffinityChoices.Cultural?" | targets ready ":" | ready ";
        string result=x.Ability+label+all.Count(q=>CityModeCard.Ready(x.Ability,q))+"/"+all.Count+
            CulturalActionGuide.Readiness(view)+" | "+string.Join(" · ",rows)+more;
        if(x.Ability==AffinityChoices.Cultural)result+=CulturalActionGuide.Rules(view);
        if(x.Ability==AffinityChoices.Expansionist && view.Map.HexTilesIncluded)
        {
            var sites=(from h in view.Map.ExploredHexTiles
                where h.VisibilityState=="LiveVisible" && !string.IsNullOrEmpty(h.DistrictName)
                join t in view.Map.ExploredTerritories on h.TerritoryIndex equals t.TerritoryIndex
                where AffinityChoices.VisibleCenter(view,t,h)
                orderby t.TerritoryIndex
                select $"T#{t.TerritoryIndex} ({h.Column},{h.Row})").ToList();
            IEnumerable<string> shownSites=unbounded?sites:sites.Take(cappedLimit);
            if(sites.Count!=0)result+=" | Visible centers for movement planning, availability checked after arrival. "+
                string.Join(", ",shownSites)+
                (!unbounded && sites.Count>cappedLimit?$" and {sites.Count-cappedLimit} more":"");
        }
        return result;
    }
}
