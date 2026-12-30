#nullable disable
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class FormationQuoteScope
    {
        public static bool Bound(IEnumerable<ulong> candidates,FormationCareQuote quote,out bool full)
        {
            full=false;
            if (quote?.MoneyExact is not >=0 || !quote.EnoughStrategicForOne.HasValue ||
                quote.ResourceEligibleUnitIds==null || candidates==null)return false;
            var all=candidates.ToArray();
            var eligible=quote.ResourceEligibleUnitIds;
            if (all.Length==0 || all.Contains(0UL) || all.Distinct().Count()!=all.Length ||
                quote.EnoughStrategicForOne!=(eligible.Length>0) || eligible.Distinct().Count()!=eligible.Length ||
                eligible.Any(id=>!all.Contains(id)))return false;
            // Both native action readers select the unfiltered price accumulator
            // when no candidate has the required strategic resources.
            full=eligible.Length==0 || FieldIdentity.SameCareSelection(all,eligible);
            return true;
        }

        public static bool Matches(ArmyCompleteState army,int viewer,bool upgrade,out bool full)
        {
            full=false;
            if (viewer<0 || army?.OwnerEmpireIndex!=viewer || army.ArmyGuid==0 ||
                army.OwnCondition?.OwnRosterVerified!=true || army.Units==null ||
                army.Units.Any(u=>u?.UnitGuid is null or 0 || (upgrade?!u.HasUpgrade.HasValue:
                    u.HealthRatio is not (>0 and <=1))) ||
                army.Units.Select(u=>u.UnitGuid).Distinct().Count()!=army.Units.Count)return false;
            var ids=army.Units.Where(u=>upgrade?u.HasUpgrade==true:u.HealthRatio<1).Select(u=>u.UnitGuid.Value);
            var quote=upgrade?army.OwnCondition.UpgradeQuote:army.OwnCondition.HealQuote;
            return Bound(ids,quote,out full);
        }

        public static bool Safe(EmpireCompleteHumanView view,ArmyCompleteState army)
        {
            var condition=army?.OwnCondition;
            if (condition==null || condition.HealQuote==null && condition.UpgradeQuote==null)return true;
            if (view?.Meta==null || view.Military?.OwnArmies==null ||
                view.Military.OwnArmies.Count(a=>a?.ArmyGuid==army.ArmyGuid)!=1)return false;
            bool Current(bool upgrade,FormationCareQuote q)
            {
                if (q==null)return true;
                if (!Matches(army,view.Meta.EmpireIndex,upgrade,out var full))return false;
                if (q.EnoughMoney.HasValue && view.Economy?.MoneyStockExact==null)return false;
                if (upgrade)return full ? army.UpgradeTotalCost.HasValue : !army.UpgradeTotalCost.HasValue;
                return full ? army.HealCostExact==q.MoneyExact && army.HealCostKnown==true && army.HealCost.HasValue :
                    !army.HealCostExact.HasValue && !army.HealCost.HasValue && army.HealCostKnown!=true;
            }
            return Current(false,condition.HealQuote) && Current(true,condition.UpgradeQuote);
        }
    }
}
