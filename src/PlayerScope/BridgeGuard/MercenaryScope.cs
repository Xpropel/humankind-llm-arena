#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class MercenaryScope
    {
        public static bool Party(MercenaryInfoDto contract,int seat) =>
            seat>=0 && contract!=null && contract.ArmyGuid!=0 &&
            (contract.RenterEmpireIndex==seat || contract.LenderEmpireIndex==seat ||
                contract.OriginalLenderEmpireIndex==seat);

        public static int? KnownPartyOrNull(EmpireCompleteHumanView view, int seat)
        {
            if (seat < 0 || view?.Meta == null || view.Meta.NumberOfMajorEmpires <= 0) return null;
            if (seat < view.Meta.NumberOfMajorEmpires)
            {
                int knownMajor = DiplomaticViewerRules.KnownMajorOrUnknown(view.Meta, seat);
                return knownMajor >= 0 ? (int?)knownMajor : null;
            }
            return view.Diplomacy?.KnownMinorFactions?.Exists(m => m != null && m.MinorEmpireIndex == seat) == true
                ? (int?)seat
                : null;
        }

        /// <remarks>@native-sentinel Returns -1 when the mercenary party is unknown or unmet; prefer <see cref="KnownPartyOrNull"/>.</remarks>
        [NativeSentinel("Legacy non-nullable wrapper returning -1 for unknown/unmet mercenary party; prefer KnownPartyOrNull.")]
        public static int KnownParty(EmpireCompleteHumanView view, int seat)
        {
            int? known = KnownPartyOrNull(view, seat);
            return known.HasValue ? known.Value : -1;
        }

        public static bool Valid(EmpireCompleteHumanView view)
        {
            if(view?.Meta==null || view.Economy?.MercenaryInfos==null)return false;
            if(!Version.TryParse(view.Meta.BridgeVersion,out var version) || version<new Version(0,6,19))return true;
            var ids=new HashSet<ulong>();
            foreach(var row in view.Economy.MercenaryInfos)
            {
                if(!Party(row,view.Meta.EmpireIndex) || !ids.Add(row.ArmyGuid) ||
                    row.MercenaryIndex!=-1 || row.PoolAllocationIndex!=-1 ||
                    row.RenterEmpireIndex>=0 && row.RenterEmpireIndex==row.LenderEmpireIndex ||
                    row.RenterEmpireIndex!=KnownParty(view,row.RenterEmpireIndex) ||
                    row.LenderEmpireIndex!=KnownParty(view,row.LenderEmpireIndex) ||
                    row.OriginalLenderEmpireIndex!=KnownParty(view,row.OriginalLenderEmpireIndex) ||
                    view.Meta.Turn<0 ||
                    row.NumberOfTurnRemaining<0 || row.NumberOfTurnRemaining==int.MaxValue ||
                    row.TurnWhenRentingStarted<0 || row.TurnWhenRentingStarted==int.MaxValue ||
                    row.TurnWhenRentingStarted>view.Meta.Turn)return false;
            }
            return true;
        }

        // Expired contracts persist only while the matching native army is
        // locked. A reinforcement setting alone cannot keep a free slot alive.
        public static bool InForce(int remaining,int slot,int? armyContract,bool locked) =>
            slot>=0 && (!armyContract.HasValue || armyContract==slot) &&
            (remaining>0 || locked && armyContract==slot);
    }
}
