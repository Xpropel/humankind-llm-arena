#nullable disable
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    /// <summary>
    /// Join diplomacy to information already disclosed to the same player in this snapshot.
    /// No per-process cache, spectator data or fallback to another empire's snapshot.
    /// </summary>
    public static partial class DiplomaticViewerRules
    {
        // A diplomatic row belongs to a directed pair, including at first contact.
        public static bool BoundContact(int viewer, int slot, int owner, int peer, bool isKnown) =>
            viewer >= 0 && slot >= 0 && viewer != slot && owner == viewer && peer == slot && isKnown;

        // The original game spells this enum PartialyKnown. Preserve the recorded spelling.
        public static bool PartialContact(MajorDiplomaticRelationDto row) =>
            row!=null && (row.IsFullyKnown==false || row.DiplomaticState=="PartialyKnown" ||
                row.Conflict?.EffectiveState=="PartialyKnown" || row.Conflict?.ExternalSubState=="PartialyKnown");

        public static bool KnowsMajor(TurnMetaAndVictoryState meta, int index)
        {
            if (meta == null || meta.EmpireIndex < 0 || index < 0 ||
                (meta.NumberOfMajorEmpires > 0 && index >= meta.NumberOfMajorEmpires)) return false;
            if (index == meta.EmpireIndex) return true;
            // The bridge builds KnownFameStandings from self and the viewer's IsKnown embassies.
            return meta.KnownFameStandings != null &&
                meta.KnownFameStandings.Exists(row => row != null && row.EmpireIndex == index);
        }

        public static bool KnowsMinor(EmpireCompleteHumanView view, int index)
        {
            var meta = view?.Meta;
            var minors = view?.Diplomacy?.KnownMinorFactions;
            if (meta == null || minors == null || meta.EmpireIndex < 0 || index < 0 ||
                index == meta.EmpireIndex ||
                (meta.NumberOfMajorEmpires > 0 && index < meta.NumberOfMajorEmpires))
                return false;
            if (meta.KnownFameStandings != null &&
                meta.KnownFameStandings.Exists(row => row != null && row.EmpireIndex == index))
                return false;
            int hits = 0;
            for (int i = 0; i < minors.Count; i++)
            {
                var minor = minors[i];
                if (minor != null && minor.MinorEmpireIndex == index) hits++;
            }
            return hits == 1;
        }

        public static bool KnowsTradePartner(EmpireCompleteHumanView view, int index) =>
            view?.Meta != null && index != view.Meta.EmpireIndex &&
            (KnowsMajor(view.Meta, index) || KnowsMinor(view, index));

        public static bool IsViewerPair(int me, int a, int b) =>
            me >= 0 && a >= 0 && b >= 0 && a != b && (me == a || me == b);

        // Only the editor can inspect a draft. Finalized and unrecognized rows must not
        // keep a response prompt open. WaitingForValidation is a submitted forced surrender.
        public static bool CanReadSurrender(int me, int winner, int loser, int editor, string status) =>
            IsViewerPair(me, winner, loser) &&
            (editor < 0 || editor == winner || editor == loser) &&
            (status == "Proposed" || status == "Countered" || status == "WaitingForValidation" ||
             (editor == me && (status == "None" || status == "Draft" || status == "Filling" || status == "WaitingToBeFilled")));

        public static bool CanReadGift(int me, int sender, int recipient, string status) =>
            IsViewerPair(me, sender, recipient) && (status == "Proposed" || status == "Countered");

        // A counter can return to the original proposer, so signer and initiator need not differ.
        public static bool IsBilateralProposal(int me, int other, int initiator, int signer) =>
            me >= 0 && other >= 0 && me != other && (initiator == me || initiator == other) &&
            (signer == me || signer == other);

        // The AI action record has no populated Money quote. For a signing action, the
        // bilateral proposition itself specifies the transfer. Proposed has only a counter price.
        public static EmbassyAccessDto ReadViewerAccess(TurnMetaAndVictoryState meta, MajorDiplomaticRelationDto relation)
        {
            var access = relation?.ViewerAccess;
            if (meta == null || access == null || access.ViewerEmpireIndex != meta.EmpireIndex ||
                access.PartnerEmpireIndex != relation.OtherEmpireIndex || meta.EmpireIndex == relation.OtherEmpireIndex ||
                !KnowsMajor(meta, relation.OtherEmpireIndex)) return null;
            return access;
        }

        public static bool CanReadGrievancePartner(EmpireCompleteHumanView view, int other)
        {
            var meta = view?.Meta;
            var dip = view?.Diplomacy;
            if (meta == null || dip == null || meta.EmpireIndex < 0 || other < 0 || other == meta.EmpireIndex ||
                (meta.NumberOfMajorEmpires > 0 && other >= meta.NumberOfMajorEmpires)) return false;
            var rel = dip.MajorRelations?.Find(r => r != null && r.OtherEmpireIndex == other);
            if (rel == null) return false;
            if (dip.GrievanceViewerEmpireIndex >= 0)
                return dip.GrievanceViewerEmpireIndex == meta.EmpireIndex && rel.OtherIsAlive==true && KnowsMajor(meta, other);
            // Older snapshots omitted either the contact table or the alive bit.
            return meta.KnownFameStandings == null || meta.KnownFameStandings.Count == 0 || KnowsMajor(meta, other);
        }

        public static bool RelatedTerm(GrievanceDto g,DemandDto d,int turn) =>
            g!=null && d!=null && g.LinkedDemandIndex>=0 && g.LinkedDemandIndex==d.Index &&
            g.AggrievedEmpireIndex==d.InitiatorEmpireIndex && g.OffenderEmpireIndex==d.TargetEmpireIndex &&
            g.AggrievedEmpireIndex!=g.OffenderEmpireIndex && g.TurnCreated<=d.TurnCreated && d.TurnCreated<=turn &&
            d.GrievanceCount>0 && g.GrievanceType==d.GrievanceType && g.TargetGainType==d.TargetGainType &&
            g.TargetTerritoryIndex==d.TargetTerritoryIndex && g.TargetGainParamName==d.TargetGainParamName &&
            g.MoneyValueExact==d.MoneyValueExact && g.MoneyValue==d.MoneyValue;

        public static bool CanReadGrievance(EmpireCompleteHumanView view, GrievanceDto grievance) =>
            grievance != null && grievance.Index >= 0 && view?.Meta != null &&
            grievance.AggrievedEmpireIndex == view.Meta.EmpireIndex && grievance.TurnCreated <= view.Meta.Turn &&
            CanReadGrievancePartner(view, grievance.OffenderEmpireIndex);

        public static bool MatchesGrievance(EmpireCompleteHumanView view, int partner, GrievanceOpportunityDto row)
        {
            if (row == null || !CanReadGrievancePartner(view, partner)) return false;
            return view.Diplomacy.Grievances != null && view.Diplomacy.Grievances.Exists(g => g != null &&
                g.Index == row.GrievanceIndex && g.OffenderEmpireIndex == partner &&
                g.AggrievedEmpireIndex == view.Meta.EmpireIndex && g.Status == "Active" && g.LinkedDemandIndex < 0 &&
                g.TurnCreated <= view.Meta.Turn && (row.TurnObserved < 0 || row.TurnObserved == g.TurnCreated) &&
                (string.IsNullOrEmpty(row.GrievanceType) || g.GrievanceType == row.GrievanceType));
        }

        public static int KnownMajorOrUnknown(TurnMetaAndVictoryState meta, int index)
        {
            return KnowsMajor(meta, index) ? index : -1;
        }

        // The engine stores demands under their initiator. Never copy rows from a reused slot,
        // a third-party negotiation, or an as-yet unidentified counterparty.
        public static bool CanReadDemand(TurnMetaAndVictoryState meta, int poolOwner, int initiator, int target)
        {
            return meta != null && initiator == poolOwner && initiator != target &&
                (initiator == meta.EmpireIndex || target == meta.EmpireIndex) &&
                KnowsMajor(meta, initiator) && KnowsMajor(meta, target);
        }

        // Demand pool indices are local to the initiator and can be reused. A price is valid only
        // for the same winner, loser, grievance count and gain type on the current player's terms.
        public static IEnumerable<int> KnownMinorTerritories(EmpireCompleteHumanView view, int minorIndex)
        {
            var territories = view?.Map?.ExploredTerritories;
            if (territories == null || minorIndex < 0) yield break;
            foreach (var territory in territories)
            {
                if (territory != null && territory.TerritoryIndex >= 0 && territory.OwnerEmpireIndex == minorIndex)
                    yield return territory.TerritoryIndex;
            }
        }

        // The military panel can include battle participants outside live sight. A rental quote
        // is a map interaction and still requires current sight and detection of this exact army.
        public static ArmyCompleteState VisibleMercenary(EmpireCompleteHumanView view, int minorIndex,
            ulong armyGuid, int tileIndex, bool visible, bool invisible)
        {
            if (!visible || invisible || minorIndex < 0 || armyGuid == 0 || tileIndex < 0) return null;
            return view?.Military?.VisibleForeignArmies?.Find(army => army != null &&
                army.ArmyGuid == armyGuid && army.OwnerEmpireIndex == minorIndex && army.TileIndex == tileIndex);
        }
    }
}
