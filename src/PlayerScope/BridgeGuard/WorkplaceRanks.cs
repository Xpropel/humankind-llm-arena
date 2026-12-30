#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class WorkplaceRanks
    {
        // Native WorkplaceTypes indices. The names in a priority list are a
        // separate ordering, not the index order of the numerical weights.
        static readonly string[] Names={"Food","Industry","Money","Science"};

        public static bool Values(bool readName,string definition,IList<string> order,int[] byWorkplace)
        {
            if(!readName || definition==null || byWorkplace==null || byWorkplace.Length!=Names.Length)return false;
            if(definition.Length>0)
                return !string.IsNullOrWhiteSpace(definition) && byWorkplace.All(x=>x==0 || x==1);
            if(order==null || order.Count!=4 || order.Distinct(StringComparer.Ordinal).Count()!=4)return false;
            for(int i=0;i<4;i++){
                int index=Array.IndexOf(Names,order[i]);
                if(index<0 || byWorkplace[index]!=3-i)return false;
            }
            return true;
        }

        // Called on a fresh own-city DTO only after a complete L1 read.
        public static bool Attach(SettlementCompleteState city,int[] values)
        {
            if(city==null || city.Status!="City" || city.SettlementGuid==0 ||
                !Values(values!=null,city.PopulationAssignmentPolicyName,city.WorkplacePriorityOrder,values) ||
                city.Workplaces==null || city.Workplaces.Count!=4 ||
                Names.Any(n=>city.Workplaces.Count(x=>x!=null && x.WorkplaceType==n)!=1))return false;
            foreach(var row in city.Workplaces)row.AssignmentPriority=values[Array.IndexOf(Names,row.WorkplaceType)];
            return true;
        }

        public static bool Complete(SettlementCompleteState city)
        {
            if(city==null || city.Status!="City" || city.SettlementGuid==0 || city.Workplaces==null ||
                city.Workplaces.Count!=4 || city.PopulationAssignmentPolicyName==null ||
                !string.IsNullOrEmpty(city.AssignmentPolicyName) && city.AssignmentPolicyName!=city.PopulationAssignmentPolicyName)return false;
            var ranks=new int[4];
            for(int i=0;i<4;i++){
                var name=Names[i];
                var slot=city.Workplaces.FirstOrDefault(x=>x!=null && x.WorkplaceType==name);
                if(slot==null || !slot.AssignmentPriority.HasValue)return false;
                ranks[i]=slot.AssignmentPriority.Value;
            }
            return Values(true,city.PopulationAssignmentPolicyName,city.WorkplacePriorityOrder,ranks);
        }

        public static bool Expert(SettlementCompleteState city)=>
            Complete(city) && city.PopulationAssignmentPolicyName.Length==0;
    }
}
