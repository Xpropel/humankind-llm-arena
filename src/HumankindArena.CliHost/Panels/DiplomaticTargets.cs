using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

/// <summary>Derive every suggested major selector from this seat and this frame only.</summary>
public static class DiplomaticTargets
{
    public const string Overview="For diplomacy, omit targetId for the overview.";
    public const string StaticFilters="Other filters include late_diplo, and (live bridge only) ability_fx:<category>:<level|name>, minor:<minorId>:relation|tendency:<axis>|treaty:<name>.";
    public const string Template=Overview+" Use the <known numeric empire index> from the current overview, optionally followed by :sphere or :exhaustion, or (live bridge only) :morale / :warscore (direct war only). "+StaticFilters;

    // Append only after pagination so guidance cannot displace a contact.
    internal static string WithPartialContactNote(EmpireCompleteHumanView view,
        IEnumerable<MajorDiplomaticRelationDto> visible,string text,int capacity)
    {
        const string note="\n- A one-way contact has no numeric diplomacy detail. Check actions in view_panel(tab=\"diplomacy\").";
        int seat=view.Meta.EmpireIndex;
        return text.Length+note.Length<=capacity && Current(view) &&
            view.Diplomacy.GrievanceViewerEmpireIndex==seat && view.UnavailableSections is {Count:0} &&
            visible.Any(r=>r.OtherEmpireIndex!=seat && r.IsFullyKnown==false)
            ? text+note : text;
    }

    public static bool Current(EmpireCompleteHumanView view) =>
        ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19);

    private static DiplomaticDetailRequest? Selection(EmpireCompleteHumanView view,int id)
    {
        var m=view.Meta;
        if (!m.IsAlive || m.Turn<0 || m.SandboxFrame<0 || m.EmpireIndex<0 || m.EmpireIndex>=m.NumberOfMajorEmpires ||
            m.KnownFameStandings==null || string.IsNullOrWhiteSpace(m.LoadId) || string.IsNullOrWhiteSpace(m.GameId) ||
            view.Diplomacy?.GrievanceViewerEmpireIndex!=m.EmpireIndex ||
            view.UnavailableSections?.Any(x=>x is "Domain1.Meta" or "Domain10.Diplomacy")==true)return null;
        var known=m.KnownFameStandings.Where(x=>x!=null && x.EmpireIndex==id).Take(2).ToArray();
        if (known is not [{ IsSelf:false, IsAlive:true }])return null;
        var q=new DiplomaticDetailRequest { Viewer=m.EmpireIndex, Partner=id, GameId=m.GameId, LoadId=m.LoadId,
            Turn=m.Turn, Kind=WarDiplomacyDetailChecks.WarScoreKind };
        var r=WarDiplomacyDetailChecks.FindConfirmedFullContactRelation(view,q);
        if (r==null || string.IsNullOrWhiteSpace(r.DiplomaticState) || r.DiplomaticState=="Eliminated" ||
            r.Conflict is { } c && (c.ViewerEmpireIndex!=m.EmpireIndex || c.PartnerEmpireIndex!=id))return null;
        return q;
    }

    public static bool CanSuggest(EmpireCompleteHumanView view,int id) => Selection(view,id)!=null;

    // A partial contact can have an action before a numeric page is available.
    // Do not repeat the requested identity or confirm whether it exists.
    public const string NumberRule="Numeric diplomacy targetId requires full contact. An action's empireId may be a partial contact.";
    public static string UnavailableNumber(EmpireCompleteHumanView view)=>
        "ERROR [UnknownDiplomacySelector] Check actions in view_panel(tab=\"diplomacy\"). No order issued. "+Hint(view);

    // The menu is unordered. Keep the original reading order on panels and rejection receipts.
    public static string Hint(EmpireCompleteHumanView view) => BuildHint(view, menu: false);
    public static string MenuHint(EmpireCompleteHumanView view) => BuildHint(view, menu: true);

    private static string BuildHint(EmpireCompleteHumanView view, bool menu)
    {
        if (!Current(view))return Template;
        const string noTargets=NumberRule+" "+StaticFilters+" "+Overview;
        if (view.Diplomacy?.MajorRelations==null)return noTargets;
        var snapshotTargets = new List<string>();
        var liveOnlyTargets = new List<string>();
        var permitted = view.Diplomacy.MajorRelations
            .Select(row => row == null ? null : Selection(view, row.OtherEmpireIndex))
            .OfType<DiplomaticDetailRequest>();
        if (menu) permitted = permitted.OrderBy(q => q.Partner);
        foreach (var q in permitted)
        {
            string number=q.Partner.ToString(CultureInfo.InvariantCulture);
            snapshotTargets.Add(number);
            snapshotTargets.Add(number+":sphere");
            if (view.LateWarTelemetry?.ViewerEmpireIndex==q.Viewer &&
                view.LateWarTelemetry.DiplomaticExhaustionAndLogs?.Count(x=>x?.OtherEmpireIndex==q.Partner)==1)
                snapshotTargets.Add(number+":exhaustion");
            liveOnlyTargets.Add(number+":morale");
            if (WarDiplomacyDetailChecks.CanQueryWarScore(view,q,out _))liveOnlyTargets.Add(number+":warscore");
            var sharedReq=new DiplomaticDetailRequest { Viewer=q.Viewer, Partner=q.Partner, GameId=q.GameId, LoadId=q.LoadId,
                Turn=q.Turn, Kind=WarDiplomacyDetailChecks.SharedUnitsKind };
            if (WarDiplomacyDetailChecks.CanQuerySharedUnits(view,sharedReq,out _))liveOnlyTargets.Add(number+":shared_units");
        }
        if (snapshotTargets.Count==0 && liveOnlyTargets.Count==0)return noTargets;
        string snapPart = string.Join(", ", snapshotTargets.Select(x => "\"" + x + "\""));
        string livePart = liveOnlyTargets.Count > 0
            ? ", and " + string.Join(", ", liveOnlyTargets.Select(x => "\"" + x + "\"")) + " (live bridge only)"
            : string.Empty;
        return Overview+" "+NumberRule+" Current diplomacy targetId values include "+snapPart+livePart+". "+StaticFilters;
    }
}
