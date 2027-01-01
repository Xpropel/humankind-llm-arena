using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static void AppendCompetitiveDeedsSection(StringBuilder sb,EmpireCompleteHumanView view,
        List<CompetitiveDeedDto> deeds,bool includeSubHeader=true)
    {
        if(includeSubHeader)sb.AppendLine("### Competitive Fame Deeds");
        sb.AppendLine("These are Fame achievements. Use city construction offers for city_queue. Multiple empires can win on the same turn.");
        bool offerCityGuide=true;
        foreach(var d in deeds)
            sb.AppendLine("- "+DeedLabel(d,view)+" | "+DeedStatus(d)+" | "+DeedReward(d)+
                DeedRequirement(view,d,true,ref offerCityGuide));
    }

    private static string? ResolveDeedTargetTitle(EmpireCompleteHumanView? view,CompetitiveDeedDto d)
    {
        if(d.IsSpecified!=true)return null;
        if(view!=null && d.ViewerEmpireIndex!=view.Meta.EmpireIndex)return null;
        if(d.DeedType=="PerTechnology" && !string.IsNullOrWhiteSpace(d.ElementName))
        {
            var nodes=view?.Technology?.AllTechnologies?.Where(n=>n.DefinitionName==d.ElementName).Take(2).ToArray();
            if(nodes!=null && nodes.Length==1)
                return OfficialEnglishLocalization.ResolveOfficialTitle(nodes[0].DefinitionName,nodes[0].LocalizedName) ?? nodes[0].DefinitionName;
            return null;
        }
        if(!string.IsNullOrWhiteSpace(d.ElementName))
            return OfficialEnglishLocalization.ResolveOfficialTitle(d.ElementName);
        if(!string.IsNullOrWhiteSpace(d.MapTargetName))
            return OfficialEnglishLocalization.ResolveOfficialTitle(d.MapTargetName) ?? d.MapTargetName;
        return null;
    }

    private static string? ResolveSpecificDeedTemplate(CompetitiveDeedDto d,string suffix)
    {
        if(string.IsNullOrWhiteSpace(d.DefinitionName))return null;
        string def=d.DefinitionName.Trim();
        string? direct=OfficialEnglishLocalization.TryResolveExactEnKey($"%{def}{suffix}");
        if(!string.IsNullOrWhiteSpace(direct))return direct;
        int lastUs=def.LastIndexOf('_');
        if(lastUs>"Fame_CompetitiveDeed_".Length)
            return OfficialEnglishLocalization.TryResolveExactEnKey($"%{def[..lastUs]}{suffix}");
        return null;
    }

    private static string? ApplyDeedPlaceholder(string? template,string? targetTitle)
    {
        if(string.IsNullOrWhiteSpace(template))return null;
        string cleaned=OfficialEnglishLocalization.CleanMarkup(template);
        if(string.IsNullOrWhiteSpace(cleaned))return null;
        if(!cleaned.Contains("{0}",StringComparison.Ordinal))return cleaned;
        return string.IsNullOrWhiteSpace(targetTitle)?null:cleaned.Replace("{0}",targetTitle,StringComparison.Ordinal);
    }

    private static string DeedLabel(CompetitiveDeedDto d,EmpireCompleteHumanView? view=null)
    {
        string? targetTitle=ResolveDeedTargetTitle(view,d);
        if(!string.IsNullOrWhiteSpace(targetTitle))
        {
            string? specTemplate=ResolveSpecificDeedTemplate(d,"SpecificTitle");
            if(!string.IsNullOrWhiteSpace(specTemplate) && specTemplate.Contains("{0}",StringComparison.Ordinal))
            {
                string? formatted=ApplyDeedPlaceholder(specTemplate,targetTitle);
                if(!string.IsNullOrWhiteSpace(formatted))return formatted;
            }
        }
        var title=ApplyDeedPlaceholder(OfficialEnglishLocalization.ResolveOfficialTitle(d.DefinitionName,d.LocalizedName),targetTitle);
        return string.IsNullOrWhiteSpace(title) || title==d.DefinitionName
            ? $"Fame achievement [{d.DefinitionName}]" : title;
    }

    private static string DeedReward(CompetitiveDeedDto d)
    {
        decimal? basis=ConstructionDuration.ObservedAmount(d.FameRewardExact,d.FameReward);
        string reward=basis.HasValue?$"`+{CityReadings.Text(basis)}` Fame base":"Base Fame unknown";
        if(d.ViewerFameRewardExact.HasValue)
            reward+=$" (your panel shows {CityReadings.Text(d.ViewerFameRewardExact)} with current bonus)";
        return reward;
    }

    private static string DeedStatus(CompetitiveDeedDto d)
    {
        if(d.IsSpecified==false)return "Open to you | Grouped target";
        if(d.WonByViewer==true)return "You won"+(d.ViewerWinningTurn.HasValue?$" on T{d.ViewerWinningTurn}":"")+Icons(d);
        if(d.CanBeWonByViewer==true)return "Open to you"+Icons(d);
        if(d.CanBeWonByViewer==false)return "Closed to you"+Icons(d);
        return d.IsCompleted==true?"Winner recorded | Your eligibility unknown":"Eligibility unknown";
    }

    private static string Icons(CompetitiveDeedDto d) => d.WinningEmpireIndices is { Count: >0 } ids
        ? " | Winners "+string.Join(", ",ids.Select(id=>id.HasValue?"E"+id:"unidentified empire")) : "";

    public static string FormatCompetitiveDeedRequirementTag(EmpireCompleteHumanView view,CompetitiveDeedDto cd,
        bool includeDescription)
    {
        bool offerCityGuide=false;
        return DeedRequirement(view,cd,includeDescription,ref offerCityGuide);
    }

    private static string DeedRequirement(EmpireCompleteHumanView view,CompetitiveDeedDto cd,
        bool includeDescription,ref bool offerCityGuide)
    {
        if(cd==null || string.IsNullOrWhiteSpace(cd.DefinitionName))return "";
        var parts=new List<string>();
        if(cd.IsSpecified==true && cd.ViewerEmpireIndex==view.Meta.EmpireIndex)
        {
            if(!string.IsNullOrWhiteSpace(cd.MapTargetName))
            {
                string? mapTitle=OfficialEnglishLocalization.ResolveOfficialTitle(cd.MapTargetName);
                parts.Add(!string.IsNullOrWhiteSpace(mapTitle) && !string.Equals(mapTitle,cd.MapTargetName,StringComparison.OrdinalIgnoreCase)
                    ? $"Target {cd.MapTargetName} (`{mapTitle}`)"
                    : "Target "+cd.MapTargetName);
            }
            if(cd.DeedType=="PerTechnology" && !string.IsNullOrWhiteSpace(cd.ElementName))
            {
                var nodes=view.Technology.AllTechnologies.Where(n=>n.DefinitionName==cd.ElementName).Take(2).ToArray();
                if(nodes.Length==1)
                {
                    var node=nodes[0];
                    string title=OfficialEnglishLocalization.ResolveOfficialTitle(node.DefinitionName,node.LocalizedName) ?? node.DefinitionName;
                    parts.Add($"Technology target Era {node.EraIndex} `{title}` (`{node.DefinitionName}`)");
                }
            }
            else if(!string.IsNullOrWhiteSpace(cd.ElementName))
            {
                string kind=cd.DeedType switch
                {
                    "PerNationalProject"=>"Project family",
                    "PerRepeatable"=>"Repeatable target",
                    "PerSettlementImprovement"=>"Improvement target",
                    _=>""
                };
                if(kind.Length>0)
                {
                    string? elemTitle=OfficialEnglishLocalization.ResolveOfficialTitle(cd.ElementName);
                    parts.Add(!string.IsNullOrWhiteSpace(elemTitle) && !string.Equals(elemTitle,cd.ElementName,StringComparison.OrdinalIgnoreCase)
                        ? $"{kind} {cd.ElementName} (`{elemTitle}`)"
                        : $"{kind} {cd.ElementName}");
                    // Once per list, next to the first disclosed target. Never inspect a city for this hint.
                    if(offerCityGuide && view.Meta.EmpireIndex>=0 && cd.DeedType=="PerRepeatable" &&
                       cd.ElementName is {Length:>11 and <=107} id && id.StartsWith("Repeatable_",StringComparison.Ordinal) &&
                       id.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_')){
                        parts.Add("Check listed Industry costs in view_panel(tab=\"cities\",targetId=\"<cityId>:projects\").");
                        offerCityGuide=false;
                    }
                }
            }
        }
        if(includeDescription || parts.Count==0)
        {
            int maxDesc=includeDescription?340:150;
            string? targetTitle=ResolveDeedTargetTitle(view,cd);
            string? text=null;
            if(!string.IsNullOrWhiteSpace(targetTitle))
            {
                string? specDesc=ResolveSpecificDeedTemplate(cd,"SpecificDescription");
                if(!string.IsNullOrWhiteSpace(specDesc) && specDesc.Contains("{0}",StringComparison.Ordinal))
                    text=ApplyDeedPlaceholder(specDesc,targetTitle);
            }
            if(string.IsNullOrWhiteSpace(text))
                text=OfficialEnglishLocalization.ResolveOfficialLocalizationText(cd.DefinitionName,maxDesc);
            if(string.IsNullOrWhiteSpace(text))
                text=ApplyDeedPlaceholder(cd.Description,targetTitle);
            if(!string.IsNullOrWhiteSpace(text))
                parts.Add(OfficialEnglishLocalization.TruncateAtWordBoundary(text,maxDesc));
        }
        if(includeDescription)
        {
            string feasibility=NationalProjectDiagnostics.FormatDeedFeasibilityNote(view,cd);
            if(!string.IsNullOrWhiteSpace(feasibility))parts.Add(feasibility);
        }
        return parts.Count==0?"":" | "+string.Join(" | ",parts);
    }

    internal static string DescribeDeed(EmpireCompleteHumanView view,CompetitiveDeedDto d) =>
        DeedLabel(d,view)+" ("+DeedReward(d)+")"+FormatCompetitiveDeedRequirementTag(view,d,false);

    internal static string DeedNotice(EmpireCompleteHumanView? view,TurnNotificationDto n)
    {
        var match=view==null?null:DeedVisibility.Notice(view,n);
        if(match==null || view==null)
            return (n.Category=="CompetitiveDeedWonByYou"?"You won a Fame achievement.":"Competitive deed update.")+
                " Inspect view_panel(tab=\"deeds\") for currently visible results.";
        string result=n.Category=="CompetitiveDeedWonByYou"?$"YOU (E{view.Meta.EmpireIndex}) won ":"Closed to you · ";
        return result+DeedLabel(match,view)+(match.ViewerWinningTurn.HasValue?$" on T{match.ViewerWinningTurn}":"")+
            " | "+DeedReward(match)+FormatCompetitiveDeedRequirementTag(view,match,false);
    }
}
