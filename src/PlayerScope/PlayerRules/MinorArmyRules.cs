#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{

    public static class MinorArmyRules
    {
        // A completed, unbesieged camp is the UI's selectable unit of transfer.
        public static bool Eligible(SettlementCompleteState s) =>
            s!=null && s.SettlementGuid!=0 && s.Status=="Camp" && s.CityFlags!=null &&
            !s.CityFlags.Split(',').Any(f=>f.Trim()=="Besieged");

        public static ArmyCompleteState Visible(EmpireCompleteHumanView v,int minor,ulong target) =>
            MinorArmyBinding.Visible(v, minor, target);

        // Only a client-side convenience list. The native give-camp request
        // reports the asking army, not which settlement the user will select.
        public static List<ulong> Choices(EmpireCompleteHumanView v,CampRequestDto row)
        {
            if (row==null || !row.CanAccept || !Bound(v,row.MinorEmpireIndex,row))return new List<ulong>();
            if (row.OfferedCampGuids is { Count: > 0 })return new List<ulong>(row.OfferedCampGuids);
            if (row.PlayerSelectsCamp==false || v.Settlements==null)return new List<ulong>();
            return v.Settlements.Where(Eligible).Select(s=>s.SettlementGuid)
                .Where(id=>v.Settlements.Count(s=>s?.SettlementGuid==id)==1).ToList();
        }

        public static bool Bound(EmpireCompleteHumanView v,int minor,CampRequestDto row)
        {
            if (row==null || row.ViewerEmpireIndex!=v.Meta.EmpireIndex || row.MinorEmpireIndex!=minor ||
                string.IsNullOrWhiteSpace(row.FailureFlags) || (row.CanAccept && row.OfferedCampGuids==null && row.PlayerSelectsCamp!=true) ||
                (row.PlayerSelectsCamp==true && row.OfferedCampGuids!=null) ||
                Visible(v,minor,row.ArmyGuid)?.TileIndex!=row.TileIndex)return false;
            if (!row.CanAccept)return row.OfferedCampGuids==null || row.OfferedCampGuids.Count==0;
            if (row.FailureFlags.Split('|',',').Any(flag=>flag.Trim()!="None"))return false;
            if (row.OfferedCampGuids==null)return row.PlayerSelectsCamp==true;
            return v.Settlements!=null && row.OfferedCampGuids.Count==row.OfferedCampGuids.Distinct().Count() &&
                row.OfferedCampGuids.All(id=>v.Settlements.Count(s=>s.SettlementGuid==id && Eligible(s))==1);
        }

        public static bool CanGive(EmpireCompleteHumanView v,int minor,ulong target,ulong camp)
        {
            if (camp==0 || Visible(v,minor,target)==null)return false;
            var rows=v.Diplomacy.KnownMinorFactions.Find(m=>m.MinorEmpireIndex==minor)?.CampRequests?.FindAll(q=>q.ArmyGuid==target);
            return rows!=null && rows.Count==1 && Bound(v,minor,rows[0]) &&
                rows[0].CanAccept && Choices(v,rows[0]).Contains(camp);
        }

        public static RentableMercenaryArmyDto HireOffer(EmpireCompleteHumanView v,int minor,ulong target)
        {
            var a=Visible(v,minor,target);
            if (a==null)return null;
            var rows=v.Diplomacy.KnownMinorFactions.Find(m=>m.MinorEmpireIndex==minor)?.RentableArmies?
                .FindAll(r=>r.ArmyGuid==target && r.Column==a.Column && r.Row==a.Row);
            if (rows==null || rows.Count!=1 || rows[0].CanRentNow!=true || rows[0].LiveRentQuote==false)return null;
            var offer=rows[0];
            decimal? cost=ReviewNumber.Charge(offer.RentCostExact,offer.RentCost);
            return cost>=0 && cost<=BalanceReading.Money(v.Economy) ? offer : null;
        }
    }
}
