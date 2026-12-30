using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class PlayerUnlockFacts
{
    internal static string Describe(TechnologyUnlockDto row)
    {
        string label=row.UnlockType;
        if(!string.IsNullOrWhiteSpace(row.UnlockElementName))
            label+=" "+OfficialEnglishLocalization.FormatDefinitionLabel(null,row.UnlockElementName);
        if(row.Amount is decimal amount && (row.UnlockType=="FameGain" || amount!=0))
            label+=" amount="+amount.ToString("G29",System.Globalization.CultureInfo.InvariantCulture);
        if(!string.IsNullOrEmpty(row.UnlockCategory) && row.UnlockCategory!="None")
            label+=" ["+row.UnlockCategory+"]";
        return label;
    }

    internal static IEnumerable<string> Current(CurrentTechnologyInfoDto info) =>
        info.NativeUnlocks==null ? info.UnlockInfo ?? [] : info.NativeUnlocks.Select(Describe);

    internal static IEnumerable<string> Slots(TechnologyNodeDto tech)
    {
        if(tech.ArmySlotSources==null)return tech.UnlockedArmySlots ?? [];
        return tech.ArmySlotSources.Where(row=>row.UnlockedByDatatableElementName==tech.DefinitionName)
            .Select(row=>(row.EraIndex is int era ? "Era"+era : "Era unknown")+
                (string.IsNullOrWhiteSpace(row.UnlockedBySubElementName)?"":" "+row.UnlockedBySubElementName));
    }

    internal static bool Grants(TechnologyNodeDto tech,string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        const StringComparison cmp = StringComparison.OrdinalIgnoreCase;
        if(tech.NativeUnlocks!=null)
            return tech.NativeUnlocks.Any(row=>row.UnlockType is "Constructible" or "Resource" &&
                string.Equals(row.UnlockElementName,key,cmp));
        return tech.UnlockedConstructibles?.Any(k=>string.Equals(k,key,cmp))==true ||
            tech.ExactUnlocks?.Any(k=>k!=null &&
                (k.Equals(key,cmp) || k.EndsWith("("+key+")",cmp)))==true;
    }

    // An engine link can point to a different technology for a ruleset or mod. Match keys,
    // never translated substrings, era numbers, or another resource with a similar name.
    public static TechnologyNodeDto? Extractor(EmpireCompleteHumanView view,string definition,
        EmpireResourceStateDto? resource=null)
    {
        var techs=view.Technology?.AllTechnologies;
        if (techs==null || techs.Count==0) return null;
        if (resource==null)
            resource=ResolveNativeExtractorResource(view,definition);
        bool live0620=ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20);
        if (resource==null && !live0620 && definition.StartsWith("Extension_Base_Strategic",StringComparison.OrdinalIgnoreCase))
        {
            var candidates=view.Economy.Resources.Where(r=>r.IsStrategic &&
                string.Equals(OfficialEnglishLocalization.NormalizeInternalResourceId(r.Name),definition["Extension_Base_".Length..],
                    StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
            if (candidates.Count>1) return null;
            resource=candidates.FirstOrDefault();
        }
        string? key=resource==null?null:OfficialEnglishLocalization.NormalizeInternalResourceId(resource.Name);
        if (!string.IsNullOrWhiteSpace(resource?.UnlockInfo))
        {
            string[] info=resource.UnlockInfo.Split('|',StringSplitOptions.TrimEntries);
            if (info.Length!=3 || !info[0].Equals("TechnologyDefinition",StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(info[1])) return null;
            var links=techs.Where(t=>t.DefinitionName==info[1]).Take(2).ToList();
            return links.Count==1?links[0]:null;
        }
        var grants=techs.Where(t=>Grants(t,definition) || !string.IsNullOrEmpty(key) && Grants(t,key)).Take(2).ToList();
        return grants.Count==1?grants[0]:null;
    }

    private static EmpireResourceStateDto? ResolveNativeExtractorResource(EmpireCompleteHumanView view, string definition)
    {
        if (string.IsNullOrWhiteSpace(definition) || view.Economy?.Resources is not { Count: > 0 } resources)
            return null;
        const StringComparison cmp = StringComparison.OrdinalIgnoreCase;
        string def = definition.Trim();

        // 1. Native resource match from AvailableConstructions.ExtractorResourceName / Districts.ExtractorResourceName / DepositDevelopmentOptions
        var matchedResKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (view.Settlements != null)
        {
            foreach (var s in view.Settlements)
            {
                if (s == null) continue;
                foreach (var ac in s.AvailableConstructions ?? Enumerable.Empty<AvailableConstructionDto>())
                {
                    if (ac != null && string.Equals(ac.DefinitionName, def, cmp) && !string.IsNullOrWhiteSpace(ac.ExtractorResourceName))
                        matchedResKeys.Add(ac.ExtractorResourceName.Trim());
                }
                foreach (var d in s.Districts ?? Enumerable.Empty<DistrictCompleteState>())
                {
                    if (d != null && string.Equals(d.DefinitionName, def, cmp) && !string.IsNullOrWhiteSpace(d.ExtractorResourceName))
                        matchedResKeys.Add(d.ExtractorResourceName.Trim());
                }
                foreach (var dep in s.DepositDevelopmentOptions ?? Enumerable.Empty<DepositDevelopmentOptionDto>())
                {
                    if (dep != null && string.Equals(dep.ExtractorDefinitionName, def, cmp))
                    {
                        if (!string.IsNullOrWhiteSpace(dep.NormalizedResourceId)) matchedResKeys.Add(dep.NormalizedResourceId.Trim());
                        else if (!string.IsNullOrWhiteSpace(dep.ResourceName)) matchedResKeys.Add(dep.ResourceName.Trim());
                    }
                }
            }
        }
        if (matchedResKeys.Count > 0)
        {
            var matched = resources.Where(r => r != null && matchedResKeys.Any(k =>
                string.Equals(r.Name, k, cmp) ||
                string.Equals(r.MapResourceName, k, cmp) ||
                string.Equals(OfficialEnglishLocalization.NormalizeInternalResourceId(r.Name),
                    OfficialEnglishLocalization.NormalizeInternalResourceId(k), cmp))).Take(2).ToList();
            if (matched.Count == 1) return matched[0];
            if (matched.Count > 1) return null;
        }

        // 2. Native WondrousDefinitionName on Economy.Resources
        var wondrous = resources.Where(r => r != null && string.Equals(r.WondrousDefinitionName, def, cmp)).Take(2).ToList();
        return wondrous.Count == 1 ? wondrous[0] : null;
    }
}
