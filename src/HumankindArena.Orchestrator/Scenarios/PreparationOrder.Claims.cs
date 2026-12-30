using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal sealed partial class PreparationOrder
{
    // Operator only. The button withdraws every outgoing claim in one embassy.
    // Bind the expected outgoing IDs before executing the ordinary player tool.
    public int[]? ExpectedWithdrawalIds {get;set;}

    private static int? ClaimNumber(string? raw) =>
        int.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out int number) &&
        raw==number.ToString(CultureInfo.InvariantCulture)?number:null;

    private bool ClaimPartner(int count,out int peer)
    {
        if (ClaimNumber(Args.GetValueOrDefault("empireId")) is not int parsedPeer)
        {
            peer=-1;
            return false;
        }
        peer=parsedPeer;
        return peer>=0 && peer<count && Seat>=0 && Seat<count && peer!=Seat;
    }

    private bool SingleGrievance(int count) => Tool=="grievance" && Args.Count==3 &&
        Args.GetValueOrDefault("action")=="demand" && ClaimPartner(count,out _) &&
        ClaimNumber(Args.GetValueOrDefault("grievanceId")).HasValue && ExpectedWithdrawalIds==null;

    private bool WithdrawalChoice(int count) => Tool=="diplomacy" && Args.Count==2 &&
        Args.GetValueOrDefault("action")=="WithdrawDemands" && ClaimPartner(count,out _) &&
        ExpectedWithdrawalIds is {Length:>0} ids && Array.TrueForAll(ids,n=>n>=0) &&
        ids.Distinct().Count()==ids.Length;

    internal bool ReviewWithdrawal(EmpireCompleteHumanView v,int count)
    {
        if (!WithdrawalChoice(count) || !ClaimPartner(count,out int peer) || v.Meta.EmpireIndex!=Seat ||
            !v.Meta.IsAlive || !DemandIdentity.Current(v.Meta) || v.UnavailableSections.Count!=0 ||
            v.Diplomacy.MajorRelations.Count(r=>r.OtherEmpireIndex==peer)!=1)return false;
        var r=v.Diplomacy.MajorRelations.Single(d=>d.OtherEmpireIndex==peer);
        if (!DiplomaticViewerRules.ConflictVisible(v.Meta,r) || r.Conflict?.DemandSourcesRead!=true ||
            r.IsAtWar!=false || string.IsNullOrWhiteSpace(DemandBinding.Review(v.Meta,v.Diplomacy.Demands,peer,"WithdrawDemands")))return false;
        var claims=v.Diplomacy.Demands.Where(d=>d.InitiatorEmpireIndex==Seat && d.TargetEmpireIndex==peer).ToArray();
        return claims.All(d=>d.Status is "Valid" or "Invalid" && d.IncomingReference==null) &&
            claims.Select(d=>d.Index).Order().SequenceEqual(ExpectedWithdrawalIds!.Order());
    }

    private bool ObservedWithdrawal(EmpireCompleteHumanView v,int count,string id,ToolProcessOutcome result)
    {
        if (!ReviewWithdrawal(v,count) || !ClaimPartner(count,out int peer) || result.AuditedActions.Count!=1 ||
            !result.Succeeded || !PlayerViewBoundary.SameFrameScope(v,result.UpdatedView))return false;
        var pair=result.AuditedActions[0];
        var p=pair.Cmd.Parameters;
        var after=result.UpdatedView;
        return pair.Cmd.ActionId==id && pair.Cmd.ActionType=="diplomatic_action" &&
            p.GetValueOrDefault("action")=="WithdrawDemands" && ClaimNumber(p.GetValueOrDefault("otherEmpireIndex"))==peer &&
            p.GetValueOrDefault("review")==DemandBinding.Review(v.Meta,v.Diplomacy.Demands,peer,"WithdrawDemands") &&
            pair.Res.ActionId==id && pair.Res.ActionType==pair.Cmd.ActionType && pair.Res.Succeeded &&
            pair.Res is {IsTimeout:false,OrderType:"OrderDiplomaticAction",OrderResponse:"Valid",PostOrderResponse:"Valid",
                         OutcomeKind:OrderOutcomeKind.Applied} &&
            after.Meta.SandboxFrame>v.Meta.SandboxFrame && after.UnavailableSections.Count==0 &&
            after.Diplomacy.MajorRelations.Count(r=>r.OtherEmpireIndex==peer && r.Conflict?.DemandSourcesRead==true)==1 &&
            !after.Diplomacy.Demands.Any(d=>d.InitiatorEmpireIndex==Seat && d.TargetEmpireIndex==peer);
    }
}
