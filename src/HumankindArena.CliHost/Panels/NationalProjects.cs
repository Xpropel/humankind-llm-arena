using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static string ProjectFlag(bool? flag)=>flag?.ToString()??"unknown";

    private static string ProjectStatus(AvailableConstructionDto item,ulong city)
    {
        string flags=string.IsNullOrWhiteSpace(item.FullFailureFlags)?item.FailureFlags:item.FullFailureFlags;
        string sites=item.ValidPlacementTilesTotalCount>=0 ?
            item.ValidPlacementTilesTotalCount.Value.ToString(CultureInfo.InvariantCulture):"unknown";
        decimal? quoted=ConstructionDuration.ObservedAmount(item.ProductionCostExact,item.ProductionCost);
        string cost=quoted.HasValue ? quoted.Value.ToString("G29",CultureInfo.InvariantCulture) : "unknown";
        return $"cityId={city} IsAvailable={item.IsAvailable} PlacementCount={sites} CatalogIndustry={cost}"+
            (item.ValidPlacementTilesTruncated==true?" (partial list)":"")+
            (string.IsNullOrWhiteSpace(flags)?"":$" FailureFlags={flags}");
    }

    private static string DefinitionReading(NationalProjectDefinitionDto d)
    {
        string next=d.HasNextProject==false?"none":d.NextProjectDefinitionName??"unknown";
        string cost=d.ProductionCostExact is decimal prodCost ? $" ProductionCost={prodCost.ToString("G29",CultureInfo.InvariantCulture)}" : "";
        string radius=d.ExclusionRadius is int exRad && exRad>=0 ? $" ExclusionRadius={exRad.ToString(CultureInfo.InvariantCulture)}" : "";
        return $"definitionName={d.DefinitionName} NationalProjectLevel={d.NationalProjectLevel?.ToString()??"unknown"} "+
            $"NeedToBeUnlocked={ProjectFlag(d.NeedToBeUnlocked)} IsUnlocked={ProjectFlag(d.IsUnlocked)} "+
            $"IsForbidden={ProjectFlag(d.IsForbidden)} LockOnCompletion={ProjectFlag(d.LockOnCompletion)} "+
            $"CanBuildProjectSite={ProjectFlag(d.CanBuildProjectSite)} NextProject={next}{cost}{radius}";
    }

    private static string LastProjectSite(EmpireCompleteHumanView view,NationalProjectDto family)
    {
        if (family.LastCompletionTileIndex is not int tile || tile<0 || family.IterationCount==0 ||
            tile>=(long)view.Meta.WorldHeight*view.Meta.WorldWidth)return "";
        var matches=(from city in view.Settlements
            from d in city.Districts
            where d.TileIndex==tile && d.DistrictGuid!=0 && d.Column==tile%view.Meta.WorldWidth &&
                d.Row==tile/view.Meta.WorldWidth && !string.IsNullOrWhiteSpace(d.DefinitionName)
            select (city.SettlementGuid,d.DefinitionName)).Take(2).ToArray();
        return matches.Length!=1?"":$"Current district at your last completion site in cityId={matches[0].SettlementGuid} "+
            $"has definitionName={matches[0].DefinitionName}.";
    }

    /// <summary>
    /// Formats a national-project history row for panel/overview display, clarifying that <c>Placed=`False`</c>
    /// on a completed project with a recorded <c>LastCompletionTileIndex</c> means no active in-progress build site
    /// with a historical location at <c>LastCompleted</c>. Preserves <c>Placed=`unknown`</c> when null.
    /// </summary>
    public static string FormatNationalProjectOverviewLine(NationalProjectDto? project, int worldWidth)
    {
        string line = FormatNationalProjectLine(project, worldWidth);
        if (line.Length == 0 || project == null || project.IsPlacedOnTerrain != false ||
            project.LastCompletionTileIndex is not int last || last < 0 || !(project.IterationCount > 0))
            return line;
        string suffix = worldWidth > 0
            ? $" (no active build site, last completion at {FormatCoord(worldWidth, last, -1, -1)})"
            : " (no active build site, past completion recorded)";
        return line.Replace(", Placed=`False`", ", Placed=`False`" + suffix, StringComparison.Ordinal);
    }

    private static bool IsNationalProjectFamilyCompleted(
        NationalProjectDto? row,
        NationalProjectDefinitionDto[] familyDefs,
        out int completedStages,
        out int totalStages)
    {
        completedStages = 0;
        totalStages = familyDefs != null ? familyDefs.Length : 0;
        if (row == null || familyDefs == null || familyDefs.Length == 0 || row.IsPlacedOnTerrain == true)
            return false;
        var levels = familyDefs
            .Where(d => d?.NationalProjectLevel is int lv && lv >= 0)
            .Select(d => d.NationalProjectLevel!.Value)
            .ToArray();
        if (levels.Length == 0)
            return false;
        int maxDefLevel = levels.Max();
        if (row.Level is not int rowLevel)
            return false;
        bool reachedMaxLevel = (rowLevel >= maxDefLevel && maxDefLevel > 0) ||
                               (row.IterationCount is int iter && iter >= familyDefs.Length && rowLevel >= maxDefLevel);
        if (!reachedMaxLevel)
            return false;
        bool allLockedOnCompletion = familyDefs.All(d => d != null && d.IsForbidden == true && d.LockOnCompletion == true);
        var finalStageDefs = familyDefs.Where(d => d != null && d.NationalProjectLevel == maxDefLevel).ToArray();
        bool finalHasNoNext = finalStageDefs.Length > 0 && finalStageDefs.All(d => d.HasNextProject == false);
        bool allForbidden = familyDefs.All(d => d != null && d.IsForbidden == true);
        if (!allLockedOnCompletion && !(finalHasNoNext && allForbidden))
            return false;
        completedStages = row.IterationCount is int ic && ic > 0 ? Math.Min(ic, familyDefs.Length) : familyDefs.Length;
        return true;
    }

    private static string FormatCompletedNationalProjectOverviewLine(
        NationalProjectDto project,
        int worldWidth,
        int completedStages,
        int totalStages)
    {
        string line = FormatNationalProjectLine(project, worldWidth);
        if (line.Length == 0) return line;
        string locPart = project.LastCompletionTileIndex is int last && last >= 0 && worldWidth > 0 && project.IterationCount != 0
            ? $"; last completion at {FormatCoord(worldWidth, last, -1, -1)}"
            : string.Empty;
        string completeTag = $", Status=COMPLETE ({completedStages}/{totalStages} stages completed{locPart}; no remaining stages)";
        return line.Replace(", Placed=`False`", completeTag, StringComparison.Ordinal)
                   .Replace(", Placed=`unknown`", completeTag, StringComparison.Ordinal);
    }

    internal const int LegacyCompactBuildableCitiesShown = 6;

    internal static string NationalProjectsOverview(EmpireCompleteHumanView view,bool compact) =>
        NationalProjectsOverviewWithLimit(view,compact,compact?LegacyCompactBuildableCitiesShown:int.MaxValue);

    internal static string NationalProjectsOverviewForPolicy(EmpireCompleteHumanView view,bool compact,PromptBudgetPolicy? policy) =>
        NationalProjectsOverviewWithLimit(
            view,
            compact,
            !compact || policy?.IsHighCapacity==true ? int.MaxValue : LegacyCompactBuildableCitiesShown);

    private static string FormatNationalProjectStageCounts(NationalProjectDefinitionDto[] defs)
    {
        int unlockedAvail=defs.Count(d=>d.IsUnlocked==true && d.IsForbidden==false);
        int unknownForbidden=defs.Count(d=>d.IsUnlocked==true && d.IsForbidden==null);
        int unknownUnlock=defs.Count(d=>d.IsUnlocked==null);
        var parts=new List<string>(3){$"`{unlockedAvail}/{defs.Length}` stage(s) unlocked & not forbidden"};
        if (unknownForbidden>0) parts.Add($"`{unknownForbidden}` unlocked with prohibition status unknown");
        if (unknownUnlock>0) parts.Add($"`{unknownUnlock}` with unlock status unknown");
        return string.Join(", ", parts);
    }

    internal static string NationalProjectsOverviewWithLimit(EmpireCompleteHumanView view,bool compact,int maxBuildableCitiesShown)
    {
        if (!NationalProjectReadings.Scoped(view))return "";
        var wp=view.WondersAndProjects;
        var families=wp.NationalProjects.Select(p=>p.Family).Concat(wp.NationalProjectDefinitions.Select(d=>d.Family))
            .Distinct(StringComparer.Ordinal).ToArray();
        if (families.Length==0)return "";
        bool InCityCatalog(string? defName)=>view.Settlements.Any(c=>
            c.AvailableConstructions.Any(a=>a.Category=="NationalProject" && a.DefinitionName==defName));
        bool InCityQueue(string? defName)=>view.Settlements.Any(c=>
            c.ConstructionQueue.Any(q=>q.Category=="NationalProject" && q.DefinitionName==defName));
        bool IsActiveEwc(string? defName)=>wp.EmpireWideConstructions.Any(w=>
            w.EmpireIndex==view.Meta.EmpireIndex && w.DefinitionName==defName);
        var visibleFamilies=new List<string>(families.Length);
        int omittedLockedFamilies=0;
        foreach (string key in families)
        {
            var records=wp.NationalProjects.Where(p=>p.Family==key).ToArray();
            var familyDefs=wp.NationalProjectDefinitions.Where(x=>x.Family==key).ToArray();
            bool hasCompactRelevance=records.Length>0 || familyDefs.Any(d=>
                InCityCatalog(d.DefinitionName) || InCityQueue(d.DefinitionName) || IsActiveEwc(d.DefinitionName) ||
                (d.IsUnlocked==true && d.IsForbidden!=true));
            if (compact && !hasCompactRelevance)
            {
                omittedLockedFamilies++;
                continue;
            }
            visibleFamilies.Add(key);
        }
        if (visibleFamilies.Count==0)return "";
        var sb=new StringBuilder(compact?"- **National Projects**":"### National Projects");
        sb.AppendLine(" — inspect a family with inspect_definition(definitionType=constructible, definitionName=<family>). "+
            "Placement requires a specific definition from the city catalogue.");
        var activeOwnProjectLocks = wp.EmpireWideConstructions
            .Where(w => w != null && w.EmpireIndex == view.Meta.EmpireIndex && w.IsArtificialWonder != true &&
                        string.Equals(w.Status, "InConstruction", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(w.DefinitionName) &&
                        wp.NationalProjectDefinitions.Any(d => d != null && string.Equals(d.DefinitionName, w.DefinitionName, StringComparison.OrdinalIgnoreCase)))
            .Select(w => w.DefinitionName!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (activeOwnProjectLocks.Length > 0)
            sb.AppendLine($"- **Active Empire National Project Lock**: {string.Join(", ", activeOwnProjectLocks)} is currently `InConstruction` (engine blocks starting another National Project while one is active; check `inspect_definition(definitionType=\"unlock_fail:<def>:<cityId>\")` for exact flags).");
        foreach (string key in visibleFamilies)
        {
            var records=wp.NationalProjects.Where(p=>p.Family==key).ToArray();
            var familyDefs=wp.NationalProjectDefinitions.Where(x=>x.Family==key).ToArray();
            if (records.Length==0)
            {
                if (familyDefs.Length>0)
                    sb.AppendLine($"- **{key}**: History unknown (no family history observed); {FormatNationalProjectStageCounts(familyDefs)}.");
                else
                    sb.AppendLine($"- **{key}**: History unknown (no family history observed).");
            }
            bool familyCompleted = false;
            foreach (var row in records)
            {
                if (IsNationalProjectFamilyCompleted(row, familyDefs, out int doneStages, out int totalStages))
                {
                    familyCompleted = true;
                    sb.AppendLine(FormatCompletedNationalProjectOverviewLine(row, view.Meta.WorldWidth, doneStages, totalStages));
                }
                else
                {
                    sb.AppendLine(FormatNationalProjectOverviewLine(row, view.Meta.WorldWidth));
                }
                if (!compact && LastProjectSite(view,row) is {Length:>0} district)sb.AppendLine("  "+district);
            }
            if (records.Length>0 && familyDefs.Length>0 && !familyCompleted)
                sb.AppendLine($"  - Remaining stages: {FormatNationalProjectStageCounts(familyDefs)}.");
            foreach (var d in familyDefs)
            {
                bool inCatalog=InCityCatalog(d.DefinitionName);
                bool active=IsActiveEwc(d.DefinitionName);
                bool unlocked=d.IsUnlocked==true && d.IsForbidden==false;
                bool unknownForbidden=d.IsUnlocked==true && d.IsForbidden==null;
                bool unknownUnlock=d.IsUnlocked==null;
                bool showLockedStage=!compact && d.IsForbidden!=true;
                if (active || inCatalog || unlocked || unknownForbidden || showLockedStage)
                {
                    string statusTag=active ? "in your empire-wide projects."
                        : inCatalog ? "in your city catalogue."
                        : unlocked ? "unlocked & available (check city eligibility/sites)."
                        : unknownForbidden ? "unlocked; prohibition status unknown (availability unconfirmed)."
                        : unknownUnlock ? "unlock status unknown (availability unconfirmed)."
                        : "locked/not yet in catalogue.";
                    string levelTag=d.NationalProjectLevel.HasValue ? $" Level={d.NationalProjectLevel.Value}" : "";
                    string costTag=d.ProductionCostExact is decimal prodCost ? $" ProductionCost={prodCost.ToString("G29",CultureInfo.InvariantCulture)}" : "";
                    string radiusTag=d.ExclusionRadius is int exRad && exRad>=0 ? $" ExclusionRadius={exRad.ToString(CultureInfo.InvariantCulture)}" : "";
                    string lockTag = d.LockOnCompletion == true ? " LockOnCompletion=True" : "";
                    string citySummary=(unlocked || inCatalog) ? FormatNationalProjectCitySummary(view, d.DefinitionName, maxBuildableCitiesShown) : "";
                    sb.AppendLine($"  - definitionName={d.DefinitionName} {statusTag}{levelTag}{costTag}{radiusTag} IsUnlocked={ProjectFlag(d.IsUnlocked)} IsForbidden={ProjectFlag(d.IsForbidden)}{lockTag}{citySummary}");
                }
            }
        }
        if (compact && omittedLockedFamilies>0)
            sb.AppendLine($"  - ({omittedLockedFamilies} locked/inactive project family(ies) omitted; inspect full catalog in view_panel(tab=\"wonders\").)");
        return sb.ToString().TrimEnd();
    }

    private static string FormatNationalProjectCitySummary(EmpireCompleteHumanView view, string? defName, int maxBuildableShown)
    {
        if (string.IsNullOrWhiteSpace(defName) || view.Settlements == null || view.Settlements.Count == 0)
            return string.Empty;
        var buildable = new List<string>();
        var blockedByFlag = new Dictionary<string, int>(StringComparer.Ordinal);
        int zeroSiteCatalog = 0;
        int totalBlocked = 0;

        foreach (var city in view.Settlements)
        {
            if (city == null || !string.Equals(city.Status, "City", StringComparison.OrdinalIgnoreCase) || city.AvailableConstructions == null)
                continue;
            var item = city.AvailableConstructions.FirstOrDefault(a =>
                a != null && string.Equals(a.DefinitionName, defName, StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrEmpty(a.Category) || string.Equals(a.Category, "NationalProject", StringComparison.OrdinalIgnoreCase)));
            if (item == null) continue;

            if (item.IsAvailable && (item.ValidPlacementTilesTotalCount == null || item.ValidPlacementTilesTotalCount > 0))
            {
                string cityName = MapIdentity.Name(city.Name, $"City_{city.SettlementGuid}");
                decimal? cost = ConstructionDuration.ObservedAmount(item.ProductionCostExact, item.ProductionCost);
                buildable.Add(cost.HasValue
                    ? $"{cityName}({cost.Value.ToString("G29", CultureInfo.InvariantCulture)})"
                    : cityName);
            }
            else if (item.IsAvailable && item.ValidPlacementTilesTotalCount == 0)
            {
                zeroSiteCatalog++;
            }
            else
            {
                totalBlocked++;
                string flag = !string.IsNullOrWhiteSpace(item.FullFailureFlags) && !item.FullFailureFlags.Equals("None", StringComparison.OrdinalIgnoreCase)
                    ? item.FullFailureFlags.Trim()
                    : (!string.IsNullOrWhiteSpace(item.FailureFlags) && !item.FailureFlags.Equals("None", StringComparison.OrdinalIgnoreCase)
                        ? item.FailureFlags.Trim()
                        : "Unavailable");
                blockedByFlag[flag] = blockedByFlag.TryGetValue(flag, out int prev) ? prev + 1 : 1;
            }
        }

        if (buildable.Count == 0 && zeroSiteCatalog == 0 && totalBlocked == 0)
            return string.Empty;

        var parts = new List<string>(3);
        if (buildable.Count > 0)
        {
            bool unbounded = maxBuildableShown == int.MaxValue;
            int limit = maxBuildableShown < 0 ? 0 : maxBuildableShown;
            string shown = unbounded
                ? string.Join(", ", buildable)
                : string.Join(", ", buildable.Take(limit));
            if (!unbounded && buildable.Count > limit) shown += $", +{buildable.Count - limit} more";
            parts.Add($"Buildable: {shown}");
        }
        if (zeroSiteCatalog > 0)
        {
            string zeroNoun = zeroSiteCatalog == 1 ? "city" : "cities";
            string zeroHint = buildable.Count == 0 ? " (check map_city ExclusionRadius/LiveVisible sight and unlock_fail)" : string.Empty;
            parts.Add($"0-site catalog: {zeroSiteCatalog} {zeroNoun} [PlacementCount=0, unplaceable this turn]{zeroHint}");
        }
        if (totalBlocked > 0)
        {
            if (blockedByFlag.Count == 1)
            {
                var only = blockedByFlag.First();
                string noun = totalBlocked == 1 ? "city" : "cities";
                parts.Add($"Blocked: {totalBlocked} {noun} [{only.Key}]");
            }
            else
            {
                string breakdown = string.Join(", ", blockedByFlag
                    .OrderByDescending(kv => kv.Value)
                    .ThenBy(kv => kv.Key, StringComparer.Ordinal)
                    .Select(kv => $"{kv.Value} [{kv.Key}]"));
                string noun = totalBlocked == 1 ? "city" : "cities";
                parts.Add($"Blocked: {totalBlocked} {noun} ({breakdown})");
            }
        }
        return " | " + string.Join("; ", parts);
    }

    public static string? InspectNationalProjectFamily(EmpireCompleteHumanView v, DefinitionInspectionRequestDto q)
    {
        if (q.DefinitionType!="constructible" || !NationalProjectReadings.OwnFamily(v,q.DefinitionName) ||
            !string.IsNullOrEmpty(q.ContextArmyId) || !string.IsNullOrEmpty(q.ContextUnitId) ||
            !string.IsNullOrEmpty(q.ChoiceName) || q.ContextTileIndex>=0 || q.DurationTurns.HasValue)return null;
        ulong? city=null;
        if (!string.IsNullOrEmpty(q.ContextCityId))
        {
            if (!ulong.TryParse(q.ContextCityId,NumberStyles.None,CultureInfo.InvariantCulture,out ulong selected) ||
                selected==0 || v.Settlements.Count(s=>s.SettlementGuid==selected)!=1)return null;
            city=selected;
        }
        var wp=v.WondersAndProjects;
        var sb=new StringBuilder();
        sb.AppendLine($"National project family {q.DefinitionName} | E{v.Meta.EmpireIndex} T{v.Meta.Turn} frame {v.Meta.SandboxFrame}");
        sb.AppendLine("Level and Iteration read the family counter. Placed reports an active build site. LastCompleted records a historical location. The district may have been removed or replaced. Check city eligibility separately.");
        var history=wp.NationalProjects.Where(p=>p.Family==q.DefinitionName).ToArray();
        var definitions=wp.NationalProjectDefinitions.Where(x=>x.Family==q.DefinitionName).ToArray();
        if (history.Length==0)sb.AppendLine("No family history was observed (completed count unknown).");
        bool familyCompleted=false;
        foreach (var record in history)
        {
            bool completed=IsNationalProjectFamilyCompleted(record, definitions, out int doneStages, out int totalStages);
            if (completed) familyCompleted=true;
            sb.AppendLine(completed
                ? FormatCompletedNationalProjectOverviewLine(record, v.Meta.WorldWidth, doneStages, totalStages)
                : FormatNationalProjectOverviewLine(record, v.Meta.WorldWidth));
            string last=LastProjectSite(v,record);
            if (last.Length>0)sb.AppendLine(last);
        }
        if (definitions.Length==0)
            sb.AppendLine("Stage definitions and unlock status are unknown in this observation.");
        else if (!familyCompleted)
            sb.AppendLine($"Stage availability: {FormatNationalProjectStageCounts(definitions)}.");
        foreach (var d in definitions)
        {
            sb.AppendLine("- "+DefinitionReading(d));
            foreach (var task in wp.EmpireWideConstructions.Where(x=>x.EmpireIndex==v.Meta.EmpireIndex &&
                x.DefinitionName==d.DefinitionName))
                sb.AppendLine($"  Own empire-wide construction status={task.Status??"unknown"}.");
            bool found=false;
            foreach (var s in v.Settlements.Where(s=>!city.HasValue || s.SettlementGuid==city))
            {
                var matches=s.AvailableConstructions.Where(x=>x.Category=="NationalProject" &&
                    x.DefinitionName==d.DefinitionName).Take(2).ToArray();
                if (s.ConstructionQueue.Any(x=>x.DefinitionName==d.DefinitionName))
                    sb.AppendLine($"  In cityId={s.SettlementGuid} queue.");
                if (matches.Length!=1)continue;
                found=true;
                sb.AppendLine("  "+ProjectStatus(matches[0],s.SettlementGuid));
            }
            if (!found)sb.AppendLine(city.HasValue
                ? $"  No unique catalogue entry in cityId={city}. Current availability and sites unknown."
                : "  No unique entry in your city catalogues. Current availability and sites unknown.");
        }
        sb.AppendLine("For effects inspect the exact stage definitionName. For placement use map_city with a city's own catalogue entry. No order was sent.");
        return sb.ToString().TrimEnd();
    }

    public static string NationalProjectPlacement(EmpireCompleteHumanView view,AvailableConstructionDto item,ulong city)
    {
        if (item.Category!="NationalProject" || !NationalProjectReadings.Scoped(view))return "";
        var stage=view.WondersAndProjects.NationalProjectDefinitions.SingleOrDefault(d=>d.DefinitionName==item.DefinitionName);
        string own=ProjectStatus(item,city);
        return stage==null?"National project family unknown. "+own:
            $"Family={stage.Family} {DefinitionReading(stage)}\n{own}";
    }
}
