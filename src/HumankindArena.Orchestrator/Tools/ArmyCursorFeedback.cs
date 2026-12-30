using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class InspectionAndMetaToolHandler
{
    private static string ArmyCursorFailureHint(EmpireCompleteHumanView view,ArmyCursorSelection q,
        bool current,long? observation,DateTimeOffset captured,string? rosterReview)
    {
        if(!current)return "";
        if(q.Cursor=="Ransack" && view.Meta.SeatObservationSequence==observation && view.Meta.CapturedAtUtc==captured &&
            PreviewReadAdvice.Ransack(view,q) is {} district)return district;
        if(q.Cursor is "StealTrade" or "Ransack")
        {
            const string check=" For a visible tile, check per-unit actions with view_panel(tab=\"military\", "+
                "targetId=\"army_actions:<armyId>:<x>,<y>\"). Route and action remain unconfirmed.";
            return check+(q.Cursor=="StealTrade"
                ? " stealing_trade:army:<armyId> only reports active theft."
                : " ransack_trade:<tile|x,y> previews trade nodes. army_upkeep(op=\"ransack\", ...) is a current-tile order.");
        }
        return q.Cursor=="Move" ? PreviewReadAdvice.SubsetMove(view,q,observation,captured)
            : TransferReviewFeedback.Advice(view,q,rosterReview);
    }
}
