#nullable disable
using System;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Only the current sender's own assets, checked against this particular recipient.
    // GiftPropositionDto.AvailableEntities contains already included assets, never selectable candidates.
    public static class GiftOfferRules
    {
        public static bool CanStart(EmpireCompleteHumanView view, MajorDiplomaticRelationDto relation)
        {
            return relation != null && relation.GiftDraft == null && relation.OtherIsAlive==true && view?.Meta != null &&
                relation.OtherEmpireIndex != view.Meta.EmpireIndex &&
                DiplomaticViewerRules.KnowsMajor(view.Meta, relation.OtherEmpireIndex) &&
                relation.AvailableActions != null && relation.AvailableActions.Exists(a =>
                    a != null && a.Action == "StartToFillGiftProposition" && a.IsAvailable &&
                    a.CanAfford && a.FailureFlags == "None");
        }

        public static bool CanEdit(EmpireCompleteHumanView view,MajorDiplomaticRelationDto relation) =>
            CanReview(view,relation) && !relation.GiftDraft.CancelOnly;

        public static bool CanReview(EmpireCompleteHumanView view,MajorDiplomaticRelationDto relation) =>
            GiftBinding.CanReview(view, relation);

        private static bool MatchesSettlementGiftType(string settlementStatus, string giftType)
        {
            if (string.Equals(giftType, "City", StringComparison.OrdinalIgnoreCase))
                return string.Equals(settlementStatus, "City", StringComparison.OrdinalIgnoreCase);
            if (string.Equals(giftType, "Camp", StringComparison.OrdinalIgnoreCase))
                return string.Equals(settlementStatus, "Camp", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(settlementStatus, "Evolving", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(settlementStatus, "Relocating", StringComparison.OrdinalIgnoreCase);
            return false;
        }

        public static bool VisibleAsset(EmpireCompleteHumanView view, ulong id, string type)
        {
            if (view?.Meta==null || id==0)return false;
            if (type=="Army")return view.Military?.OwnArmies?.Exists(a=>a!=null && a.ArmyGuid==id &&
                a.OwnerEmpireIndex==view.Meta.EmpireIndex)==true;
            return (type=="City" || type=="Camp") && view.Settlements?.Exists(s=>s!=null && s.SettlementGuid==id &&
                MatchesSettlementGiftType(s.Status, type))==true;
        }

        public static bool Owns(EmpireCompleteHumanView view, ulong id, string type)
        {
            if (view?.Meta == null || id == 0) return false;
            if (type == "Army")
                return view.Military?.OwnArmies?.Exists(a => a != null && a.ArmyGuid == id &&
                    a.OwnerEmpireIndex == view.Meta.EmpireIndex && !a.IsMercenary) == true;
            return (type == "City" || type == "Camp") &&
                view.Settlements?.Exists(s => s != null && s.SettlementGuid == id && !s.IsCapital &&
                    MatchesSettlementGiftType(s.Status, type)) == true;
        }

        public static bool CanSelect(EmpireCompleteHumanView view, MajorDiplomaticRelationDto relation, ulong id)
        {
            return (CanEdit(view,relation) || CanStart(view, relation)) && relation.GiftCandidates?.Exists(c => c != null &&
                c.EntityGuid == id && !c.IsIncluded && c.FailureFlags == "None" && Owns(view, id, c.GiftType)) == true;
        }
    }
}
