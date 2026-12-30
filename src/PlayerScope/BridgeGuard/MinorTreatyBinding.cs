#nullable disable
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class MinorFactionRelationDtoExtensions
    {

        public static string ReplacedBy(this MinorFactionRelationDto source, string treaty)
        {
            if (!source.EnactedTreatiesKnown || string.IsNullOrEmpty(treaty))return "";
            foreach (var group in source.PatronageGroups)
                if (group.Treaties.Exists(x=>string.Equals(x,treaty,System.StringComparison.OrdinalIgnoreCase)))
                    foreach (string current in source.EnactedTreaties)
                        if (!string.Equals(current,treaty,System.StringComparison.OrdinalIgnoreCase) &&
                            group.Treaties.Exists(x=>string.Equals(x,current,System.StringComparison.OrdinalIgnoreCase)))
                            return current;
            return "";
        }

        public static bool SameReplacement(this MinorFactionRelationDto shown,MinorFactionRelationDto live,
            string treaty,string expected)
        {
            if (shown==null || live==null || shown.MinorEmpireIndex!=live.MinorEmpireIndex ||
                string.IsNullOrWhiteSpace(treaty) || expected==null)return false;
            bool Matches(MinorFactionRelationDto row)
            {
                if (!row.EnactedTreatiesKnown || row.EnactedTreaties==null || row.PatronageGroups==null ||
                    row.EnactedTreaties.Count!=row.EnactedTreatiesCount)return false;
                if (row.EnactedTreaties.Count==0)return expected.Length==0;
                var groups=row.PatronageGroups.FindAll(g=>g?.Treaties!=null && g.Treaties.Contains(treaty));
                if (groups.Count!=1)return false;
                var prior=row.EnactedTreaties.FindAll(name=>name!=treaty && groups[0].Treaties.Contains(name));
                return expected.Length==0 ? prior.Count==0 : prior.Count==1 && prior[0]==expected;
            }
            return Matches(shown) && Matches(live) &&
                shown.EnactedTreaties.Contains(treaty)==live.EnactedTreaties.Contains(treaty);
        }

        public static decimal? TreatyInfluenceCostExact(this MinorFactionRelationDto source,int slot)
        {
            if (source==null || slot<0)return null;
            var prices=source.EnactTreatyCostsExact;
            if (prices!=null && prices.Count>0)
                return slot<prices.Count && prices[slot]>=0 ? prices[slot] : null;
            return slot<source.EnactTreatyCosts?.Count ?
                ReviewNumber.Charge(null,source.EnactTreatyCosts[slot]) : null;
        }

    }
}
