using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // This is an empire order. Repeat neither the verdict nor a city identifier
    // alongside each settlement's own local operations.
    internal static IEnumerable<string> ReleasableWonders(EmpireCompleteHumanView view)
    {
        if (view.Meta.EmpireIndex<0 || view.WondersAndProjects?.ArtificialWonders==null)yield break;
        int seat=view.Meta.EmpireIndex;
        foreach (var group in view.WondersAndProjects.ArtificialWonders.Where(w=>w!=null &&
            !string.IsNullOrWhiteSpace(w.DefinitionName)).GroupBy(w=>w.DefinitionName,StringComparer.Ordinal))
        {
            if (group.Count()!=1)continue;
            var w=group.First();
            if (w.IsClaimedByViewer && w.ClaimerEmpireIndex==seat && w.ClaimedByEmpireIndex==seat &&
                w.Status=="Claimed" && !w.IsBuilt && !w.IsInConstruction && w.BuiltTileIndex<0 &&
                w.UnclaimAvailabilityKnown && w.CanUnclaimNow &&
                !view.WondersAndProjects.EmpireWideConstructions.Any(p=>p.EmpireIndex==seat &&
                    p.IsAllocated && p.DefinitionName==w.DefinitionName))yield return w.DefinitionName;
        }
    }

    public static string? WonderRelease(EmpireCompleteHumanView view)
    {
        if (!LiveSocietyReadout.Current(view))return null;
        var calls=ReleasableWonders(view).Select(name=>
            $"`city_admin(op=\"unclaim_wonder\", item={System.Text.Json.JsonSerializer.Serialize(name)})`").ToList();
        return calls.Count==0 ? null : "- **Empire action** Release an unplaced wonder claim. Omit cityId. No Influence refund. "+
            string.Join(" | ",calls);
    }

    private static string FormatAdminTargetSummary(SettlementActionSummaryDto row)
    {
        string op = row.OperationName;
        if (row.AvailabilityKnown != true) return $"{op}=unknown";
        if (row.CanDoNow)
        {
            string note = op == "unclaim_wonder" ? ", no Influence refund" : string.Empty;
            return $"{op}=READY(`{row.ItemName}`{note})";
        }
        return HasEngineFlagText(row.FailureFlags)
            ? $"{op}=LOCKED(`{row.FailureFlags}`, `{row.ItemName}`)"
            : $"{op}=unavailable (`{row.ItemName}`)";
    }

    // Older snapshots supplied per-target diagnostics but no aggregate availability marker.
    private static string FormatLegacyAdminTarget(EmpireCompleteHumanView? view, string op)
    {
        string token;
        switch (op)
        {
            case "unclaim_wonder":
                // Engine unclaim predicate lives on ArtificialWonderDto (CanUnclaimNow / UnclaimFailureFlags);
                // the settlement-level summary is fail-closed by design, so cross-reference the wonder rows.
                var ownClaimedWonders = view?.WondersAndProjects?.ArtificialWonders?
                    .Where(w => w != null && w.IsClaimedByViewer)
                    .ToList();
                if (ownClaimedWonders != null && ownClaimedWonders.Count > 0)
                {
                    var unclaimReady = ownClaimedWonders.FirstOrDefault(w => w.CanUnclaimNow);
                    var unclaimLocked = ownClaimedWonders.FirstOrDefault(w => !w.CanUnclaimNow && HasEngineFlagText(w.UnclaimFailureFlags));
                    if (unclaimReady != null)
                        token = $"unclaim_wonder=READY(`{unclaimReady.DefinitionName}`, no Influence refund)";
                    else if (unclaimLocked != null)
                        token = $"unclaim_wonder=LOCKED(`{unclaimLocked.UnclaimFailureFlags}`, `{unclaimLocked.DefinitionName}`)";
                    else
                        token = "unclaim_wonder=unknown";
                }
                else
                {
                    token = "unclaim_wonder=unknown (no own claimed Wonder)";
                }
                break;
            default: return $"{op}=unknown";
        }
        return token;
    }
}
