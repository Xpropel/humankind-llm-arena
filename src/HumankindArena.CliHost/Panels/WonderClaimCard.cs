using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // Claim eligibility, the original claimant and the current owner are
    // independent observations. A hidden owner never reopens a built wonder.
    public static string WonderClaimCard(EmpireCompleteHumanView view, ArtificialWonderDto w) =>
        WonderClaimCard(view, w, omitClaimFlags: false);

    internal static string WonderClaimCard(EmpireCompleteHumanView view, ArtificialWonderDto w, bool omitClaimFlags)
    {
        string Identity(int? id)=>id is int seat && seat>=0 && DiplomaticViewerRules.KnowsMajor(view.Meta,seat)
            ? "E"+seat.ToString(System.Globalization.CultureInfo.InvariantCulture) : "unreported";
        string status=string.IsNullOrWhiteSpace(w.Status) ? "unreported" : w.Status;
        string flags=omitClaimFlags || string.IsNullOrWhiteSpace(w.ClaimFailureFlags) ? "" : " | ClaimFlags="+w.ClaimFailureFlags;
        string can=w.ClaimCheckKnown==true ? w.CanClaimNow.ToString() : "unreported";
        bool open=status=="Unclaimed" && !w.IsBuilt && !w.IsInConstruction && w.ClaimerEmpireIndex is not >=0 &&
            w.ClaimedByEmpireIndex is not >=0 && w.CurrentEmpireIndex is not >=0;
        string state="Status="+status+" | CanClaimNow="+can;
        if(open)return state+(w.ClaimCheckKnown==true && w.CanClaimNow ? " | CLAIMABLE" : "")+flags;
        if(status=="Claimed" && !w.IsBuilt && !w.IsInConstruction)
        {
            string claimedBy = Identity(w.ClaimerEmpireIndex);
            string ownerExtra = w.CurrentEmpireIndex is int cur && cur >= 0 && cur != w.ClaimerEmpireIndex
                ? " | CurrentOwner=" + Identity(w.CurrentEmpireIndex)
                : "";
            return "Status=Claimed (unplaced/unbuilt) | ClaimedBy=" + claimedBy + ownerExtra + flags;
        }
        return state+" | ClaimedBy="+Identity(w.ClaimerEmpireIndex)+" | CurrentOwner="+Identity(w.CurrentEmpireIndex)+flags;
    }
}
