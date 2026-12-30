using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

// Use the same seat's static catalog. No relation, offer, entitlement or effect is inferred.
internal static class AgreementPreviewGuide
{
    private static bool Label(string? s) => s is { Length:>0 and <=96 } &&
        FormationButtonChecks.Identifier(s) && !char.IsDigit(s[0]);

    private static bool Current(EmpireCompleteHumanView v) =>
        v?.Meta is {IsAlive:true,WorldSeed:null,EmpireIndex:>=0,Turn:>0,SandboxFrame:>=0,
            SeatObservationSequence:>0,EmpireGuid:>0} m && m.CapturedAtUtc!=default &&
        m.EmpireIndex<m.NumberOfMajorEmpires && PlayerViewBoundary.SupportsLiveOrders(m.BridgeVersion) &&
        !string.IsNullOrWhiteSpace(m.GameId) && !string.IsNullOrWhiteSpace(m.LoadId) &&
        v.Diplomacy?.GrievanceViewerEmpireIndex==m.EmpireIndex && v.UnavailableSections is {Count:0};

    private static AgreementCatalogEntry[]? Rows(EmpireCompleteHumanView view)
    {
        if(view.Diplomacy?.AgreementCatalog is not {Count:>0 and <=128} list ||
            list.Any(r=>r==null || !Label(r.Category) || !Label(r.Ability) || r.Level<0))return null;
        var rows=list.ToArray();
        foreach(var group in rows.GroupBy(r=>r.Category,StringComparer.OrdinalIgnoreCase))
            if(group.Any(r=>r.Category!=group.Key) || group.Select(r=>r.Level).Distinct().Count()!=group.Count() ||
                group.Select(r=>r.Ability).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=group.Count())return null;
        return rows;
    }

    internal static string Rejected(EmpireCompleteHumanView view,NativeExtraQueryRequest q,string selector)
    {
        const string missing="Agreement catalog unavailable for this snapshot. Refresh the diplomacy panel. No order sent.";
        bool current=Current(view);
        bool legacy=view.Meta.WorldSeed==null && Version.TryParse(view.Meta.BridgeVersion,out var version) &&
            version>=new Version(0,6,10) && version<new Version(0,6,19);
        if(!NativeExtrasChecks.MatchesView(view,q) || q.Kind!=NativeExtrasChecks.DiplomaticAbilityKind ||
            view.Diplomacy?.GrievanceViewerEmpireIndex is int reader && reader>=0 && reader!=view.Meta.EmpireIndex ||
            !current && !legacy || Rows(view) is not {} rows)return missing;
        string why="";
        if(current && q.AgreementLevel is int level && q.DiplomaticAbilityName==null && Label(q.AgreementCategory))
        {
            bool known=rows.Any(r=>string.Equals(r.Category,q.AgreementCategory,StringComparison.OrdinalIgnoreCase));
            int matches=rows.Count(r=>r.Level==level);
            if(!known)
                why="This catalog has no matching agreement category. "+
                    (matches>1?FormattableString.Invariant($"Level {level} occurs in {matches} categories. "):"");
            else if(!rows.Any(r=>r.Level==level && string.Equals(r.Category,q.AgreementCategory,StringComparison.OrdinalIgnoreCase)))
                why="This level is absent from the selected agreement category. ";
            if(why.Length!=0)why+="Choose a category and a level from the same group below. ";
        }
        string echo=selector.Length<=208 && selector.Split(':').All(FormationButtonChecks.Identifier)
            ? $" in `{selector}`" : "";
        string available=string.Join(" / ",rows.GroupBy(r=>r.Category).Select(g=>g.Key+" "+
            string.Join(", ",g.Select(r=>FormattableString.Invariant($"{r.Level}={r.Ability}")))));
        return "Unrecognized diplomatic agreement ability"+echo+". "+why+
            "Use `diplomacy/ability_fx:<category>:<level|abilityName>` or a unique ability name. "+available+
            " Culture affinities use `view_panel(tab=\"cultures\")`. `use_affinity` is a separate action. No order sent.";
    }

    // Render only unambiguous, compact runs. Never invent intermediate levels or drop a category.
    internal static string Schema(EmpireCompleteHumanView view)
    {
        if(!Current(view) || Rows(view) is not {} rows)return "";
        var groups=new List<string>();
        foreach(var g in rows.GroupBy(r=>r.Category).OrderBy(g=>g.Key,StringComparer.Ordinal))
        {
            int lo=g.Min(r=>r.Level),hi=g.Max(r=>r.Level);
            if((long)hi-lo+1!=g.Count())return "";
            groups.Add(lo==hi?FormattableString.Invariant($"{g.Key} {lo}"):
                FormattableString.Invariant($"{g.Key} {lo}-{hi}"));
        }
        string note=" For ability_fx, pick one integer level in its agreement category ("+
            string.Join(", ",groups)+"). Effects only.";
        return note.Length<=192?note:"";
    }
}
