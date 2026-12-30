using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    public static bool IsLinkedConflict(MajorDiplomaticRelationDto r) =>
        r.WarScoreStatus=="Linked" || r.IsAtWar==true && r.DiplomaticState=="VassalToExternal" && r.WarStartingTurn<0;

    public static string ContactLabel(MajorDiplomaticRelationDto r) =>
        DiplomaticViewerRules.Meeting(r) switch { true => "Met", false => "PartialyKnown", _ => "Unknown" };

    public static string ContactNote(MajorDiplomaticRelationDto r) =>
        DiplomaticViewerRules.PartialContact(r) ? " (one-way contact)" : "";

    internal static string ContactNote(MajorDiplomaticRelationDto r,EmpireCompleteHumanView view) =>
        DiplomaticTargets.Current(view) && DiplomaticViewerRules.PartialContact(r)
            ? " (one-way contact, no numeric diplomacy detail)" : ContactNote(r);

    public static string PeerLifeLabel(EmpireCompleteHumanView view, MajorDiplomaticRelationDto relation) =>
        relation.OtherIsAlive==true ? "" :
        relation.OtherIsAlive==false ? " | Alive=`False`" :
        ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17) ? " | Alive=`Unknown`" : "";

    public static string WarScoreLabel(MajorDiplomaticRelationDto r) =>
        IsLinkedConflict(r) ? " (linked war through vassalage, no separate bilateral score)" :
        r.WarScoreStatus=="Transition" ? " (relation is changing, refresh)" : r.IsAtWar==true?" (current war)":"";

    public static string OtherSupport(MajorDiplomaticRelationDto r) =>
        r.TheirWarSupportKnown==false?"Unknown":DiplomacyNumbers.Support(r.TheirWarSupport);

    private static bool CanShowScore(MajorDiplomaticRelationDto r) =>
        !IsLinkedConflict(r) && (string.IsNullOrEmpty(r.WarScoreStatus) || r.IsAtWar==true && r.WarScoreStatus=="Direct");

    internal static string OwnScore(MajorDiplomaticRelationDto r) =>
        CanShowScore(r)?(r.MyCurrentWarScoreExact?.ToString("G29") ?? DiplomacyNumbers.Support(r.MyWarScore)):"Unknown";

    public static string CurrentWarScore(MajorDiplomaticRelationDto r,bool detailed=false)
    {
        if (IsLinkedConflict(r)) return "No separate score";
        if (r.WarScoreStatus=="None" && r.IsAtWar==false) return "No current war";
        if (!CanShowScore(r)) return "Unknown";
        if (r.MyCurrentWarScoreExact.HasValue && r.TheirCurrentWarScoreExact.HasValue)
            return $"{r.MyCurrentWarScoreExact:G29}/{r.TheirCurrentWarScoreExact:G29}";
        var mine=detailed?r.MyCurrentWarScore??r.MyWarScore:r.MyWarScore??r.MyCurrentWarScore;
        var theirs=detailed?r.TheirCurrentWarScore??r.TheirWarScore:r.TheirWarScore??r.TheirCurrentWarScore;
        return mine.HasValue && theirs.HasValue?$"{DiplomacyNumbers.Support(mine)}/{DiplomacyNumbers.Support(theirs)}":"Unknown";
    }
}
