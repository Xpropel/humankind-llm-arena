using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Extra player detail only, after the normal draft decision. Never authorizes a move.
    private static string SurrenderTerritoryNote(int me,SurrenderSelection q,GameActionCommandDto cmd,
        GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        SurrenderPropositionDto? draft,SurrenderPropositionDto? next)
    {
        const string order="OrderChangeSurrenderTerritoryState";
        var a=before.Meta;var b=after.Meta;
        if(a.BridgeVersion!="0.6.20" || a.BridgeVersion!=b.BridgeVersion || !PlayerViewBoundary.SameFrameScope(before,after) ||
           string.IsNullOrWhiteSpace(a.GameId) || string.IsNullOrWhiteSpace(a.LoadId) ||
           a.WorldSeed.HasValue || b.WorldSeed.HasValue || !a.IsAlive || !b.IsAlive ||
           me<0 || a.EmpireIndex!=me || a.Turn<1 || a.SandboxFrame<0 || a.SandboxFrame>=b.SandboxFrame ||
           a.SeatObservationSequence is not long start || start<1 || b.SeatObservationSequence is not long finish ||
           start>=finish || a.CapturedAtUtc==default || a.CapturedAtUtc.Offset!=TimeSpan.Zero ||
           b.CapturedAtUtc.Offset!=TimeSpan.Zero || a.CapturedAtUtc>=b.CapturedAtUtc ||
           !q.Force || q.Submit || q.EditCount!=1 || q.Lands.Count!=1 ||
           q.Lands.Single() is not {Key:>=0,Value:true} chosen ||
           string.IsNullOrWhiteSpace(cmd.ActionId) || ticket.ActionId!=cmd.ActionId || ticket.ActionType!=cmd.ActionType ||
           ticket.OrderType!=order || !ticket.Succeeded || ticket.IsTimeout || ticket.OrderResponse!="Valid" ||
           ticket.PostOrderResponse!="Valid" || ticket.PostOrderResponseValue!=1 ||
           draft==null || next==null || !SurrenderBinding.IsPrivateOffer(draft) || !SurrenderBinding.SameOffer(draft,next))return "";
        int id=chosen.Key;
        bool Visible(EmpireCompleteHumanView view,SurrenderPropositionDto d,bool included)
        {
            if(view.UnavailableSections is not {Count:0} || view.Diplomacy.SurrenderPropositions is not [var only] ||
               !ReferenceEquals(only,d) || !q.OwnDraft(me,d) || d.Status!="None" ||
               d.EditorSlot!="ForcedOtherToSurrenderProposition" || d.ProposedAtTurn.HasValue ||
               d.IsForced.HasValue || d.IncludedTermsComplete!=true || d.ReceivesEdits!=true ||
               !SurrenderSelection.Confirmed(view,d) || view.Map?.ExploredTerritories?.Count(t=>t?.TerritoryIndex==id)!=1 ||
               d.TerritoryTerms.Where(t=>t.TerritoryIndex==id).Take(2).ToArray() is not [var row] ||
               row.Included!=included || row.TargetedByDemandCount!=0 || row.FailureFlags!="None")return false;
            return d.IncludedTerritoryIndices.Count(x=>x==id)==(included?1:0);
        }
        if(!Visible(before,draft,false) || !Visible(after,next,true) ||
           !draft.IncludedTerritoryIndices.Append(id).Order().SequenceEqual(next.IncludedTerritoryIndices.Order()))return "";
        return FormattableString.Invariant($" Territory {id} changed from excluded to included in this draft. No transfer confirmed.");
    }
}
