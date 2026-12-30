using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Only for the two current protocol readbacks below. A seat can still cancel
    // its own obsolete gift editor when the addressee is gone.
    private static bool BilateralWindow(GameActionCommandDto command,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        MajorDiplomaticRelationDto prior,MajorDiplomaticRelationDto now,int peer)
    {
        static bool Contact(TurnMetaAndVictoryState m,MajorDiplomaticRelationDto r,int other)
        {
            static bool Removed(string? state)=>state is "PartialyEliminated" or "BothEliminated" or "Eliminated";
            return m.IsAlive && m.EmpireIndex>=0 && m.EmpireIndex<m.NumberOfMajorEmpires && m.WorldSeed==null &&
                m.SeatObservationSequence>0 && m.CapturedAtUtc!=default && m.CapturedAtUtc.Offset==TimeSpan.Zero &&
                other>=0 && other!=m.EmpireIndex && other<m.NumberOfMajorEmpires &&
                m.KnownFameStandings?.Where(x=>x?.EmpireIndex==other).Take(2).ToArray() is [{IsSelf:false,IsAlive:true}] &&
                r.OtherEmpireIndex==other && r.OtherIsAlive==true && r.IsFullyKnown==true &&
                !DiplomaticViewerRules.PartialContact(r) && !string.IsNullOrWhiteSpace(r.DiplomaticState) &&
                r.DiplomaticState!="Unknown" && !Removed(r.DiplomaticState) &&
                !Removed(r.Conflict?.RelationState) && !Removed(r.Conflict?.EffectiveState) && !Removed(r.Conflict?.ExternalSubState);
        }

        var a=before.Meta;var b=after.Meta;
        return BoundNativeChange(command,ticket,"OrderDiplomaticAction",before,after) &&
            ConsistentNativeResult(ticket) && IdentifiedObservation(before) &&
            command.Parameters.Count==3 && command.Parameters.GetValueOrDefault("otherEmpireIndex")==
                peer.ToString(CultureInfo.InvariantCulture) &&
            !string.IsNullOrEmpty(command.Parameters.GetValueOrDefault("review")) &&
            a.EmpireGuid!=0 && a.EmpireGuid==b.EmpireGuid && a.NumberOfMajorEmpires==b.NumberOfMajorEmpires &&
            a.Turn>0 && a.WorldWidth>0 && a.WorldHeight>0 && Contact(a,prior,peer) && Contact(b,now,peer) &&
            b.SeatObservationSequence>a.SeatObservationSequence && b.CapturedAtUtc>a.CapturedAtUtc;
    }

    // The Bridge suppresses incoming rows for unavailable contacts. An absent
    // row and a simultaneous treasury change cannot replace a readable peer.
    private static bool ObservableGiftReply(GameActionCommandDto command,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        MajorDiplomaticRelationDto prior,MajorDiplomaticRelationDto now,int peer) =>
        BilateralWindow(command,ticket,before,after,prior,now,peer) &&
        before.Diplomacy.PendingGifts?.All(x=>x!=null)==true && after.Diplomacy.PendingGifts?.All(x=>x!=null)==true;

    private static bool TransferredDraftFocus(GameActionCommandDto command,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,MajorDiplomaticRelationDto prior,
        MajorDiplomaticRelationDto now,SurrenderPropositionDto selected,int peer)
    {
        int me=before.Meta.EmpireIndex;
        bool War(MajorDiplomaticRelationDto r)=>r is {IsAtWar:true,DiplomaticState:"War",WarScoreStatus:"Direct",
            Conflict:{SurrenderSlotsRead:true,RelationState:"War",EffectiveState:"War"}} &&
            r.WarStartingTurn>=0 && r.WarStartingTurn<=before.Meta.Turn && r.TurnWhenStateBegun==r.WarStartingTurn &&
            (r.WarInitiatorEmpireIndex==me || r.WarInitiatorEmpireIndex==peer);
        bool Pair(SurrenderPropositionDto d)=>d.WinnerEmpireIndex==me && d.LoserEmpireIndex==peer ||
            d.WinnerEmpireIndex==peer && d.LoserEmpireIndex==me;
        bool Complete(EmpireCompleteHumanView v,SurrenderPropositionDto d)=>
            d is {Status:"None",IsForced:null,ProposedAtTurn:null,IncludedTermsComplete:true} && d.EmpireToFill==me &&
            SurrenderBinding.IsPrivateOffer(d) && v.Diplomacy.SurrenderPropositions.Count(x=>x.OfferReference==d.OfferReference)==1 &&
            SurrenderDecision.HasUnambiguousTerms(d) && SurrenderSelection.Confirmed(v,d);
        if (!BilateralWindow(command,ticket,before,after,prior,now,peer) || !War(prior) || !War(now) ||
            prior.WarStartingTurn!=now.WarStartingTurn || prior.WarInitiatorEmpireIndex!=now.WarInitiatorEmpireIndex ||
            prior.AvailableActions?.Where(x=>x?.Action=="CancelSurrenderProposition").Take(2).ToArray() is not
                [{IsAvailable:true,CanAfford:true,FailureFlags:"None"}] ||
            command.Parameters.GetValueOrDefault("op")!="cancel" || !Complete(before,selected) ||
            selected.WinnerEmpireIndex!=peer || selected.LoserEmpireIndex!=me || selected.ReceivesEdits!=true ||
            command.Parameters["review"]!=SurrenderSelection.Review(selected) ||
            after.Diplomacy.SurrenderPropositions.Any(x=>x.OfferReference==selected.OfferReference))return false;
        var initial=before.Diplomacy.SurrenderPropositions.Where(Pair).Take(3).ToArray();
        if (initial.Length!=2 || initial.Where(x=>x.EditorSlot=="ForcedOtherToSurrenderProposition").ToArray()
                is not [{ReceivesEdits:false,MustIncludeDemands:null} locked] ||
            after.Diplomacy.SurrenderPropositions.Where(Pair).Take(2).ToArray() is not
                [{EditorSlot:"ForcedOtherToSurrenderProposition",ReceivesEdits:true,MustIncludeDemands:not null} unlocked] ||
            locked.WinnerEmpireIndex!=me || !Complete(before,locked) || !Complete(after,unlocked) ||
            !SurrenderBinding.SameOffer(locked,unlocked) || locked.WinnerWarScoreExact==null ||
            locked.OverallDemandCostExact==null)return false;
        // Only the active editor exposes MustIncludeDemands. Compare every other
        // field, including term order, without changing either player snapshot.
        static JsonObject? Terms(SurrenderPropositionDto d)
        {
            if (JsonSerializer.SerializeToNode(d) is not JsonObject copy ||
                !copy.Remove(nameof(d.ReceivesEdits)) || !copy.Remove(nameof(d.MustIncludeDemands)))return null;
            return copy;
        }
        try { return Terms(locked) is {} original && JsonNode.DeepEquals(original,Terms(unlocked)); }
        catch (Exception e) when (e is ArgumentException or JsonException or NotSupportedException)
        {
            System.Diagnostics.Trace.TraceWarning("Draft terms could not be compared ({0}). Retaining the pending receipt.", e.GetType().Name);
            return false;
        }
    }
}
