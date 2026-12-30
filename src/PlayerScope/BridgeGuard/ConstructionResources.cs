#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    /// <summary>Bind a prerequisite to exactly one appeared row in the viewer's ledger.
    /// A map code alone is not the name of an economic resource. No global lookup,
    /// deposit position, hidden resource, or guessed numeric suffix is used.</summary>
    public static class ConstructionResources
    {
        public static EmpireResourceStateDto Match(IList<EmpireResourceStateDto> ledger,ResourceRequirementDto need)
        {
            if (ledger==null || need==null || string.IsNullOrWhiteSpace(need.ResourceName))return null;
            EmpireResourceStateDto found=null;
            for (int i=0;i<ledger.Count;i++)
            {
                var row=ledger[i];
                if (row==null || !string.Equals(row.MapResourceName,need.ResourceName,StringComparison.Ordinal))continue;
                if (found!=null || !row.HasAppeared || !row.IsDiscovered || row.HaveGodAccess==true ||
                    string.IsNullOrWhiteSpace(row.Name) || (!string.IsNullOrEmpty(need.ResourceDefinitionName) &&
                    !string.Equals(row.Name,need.ResourceDefinitionName,StringComparison.Ordinal)))return null;
                found=row;
            }
            return found;
        }

        public static List<ResourceRequirementDto> Visible(IList<EmpireResourceStateDto> ledger,List<ResourceRequirementDto> rows)
        {
            var result=new List<ResourceRequirementDto>();
            if (rows==null)return result;
            foreach (var item in rows)
            {
                var row=Match(ledger,item);
                if (row==null)continue;
                // The L1 fact list can be shared by multiple constructibles.
                // Never edit a source list or inherit its default false flag.
                result.Add(new ResourceRequirementDto
                {
                    ResourceName=row.MapResourceName,ResourceDefinitionName=row.Name,IsStrategic=row.IsStrategic,
                    MinimalLevelAccess=item.MinimalLevelAccess,OptimalLevelAccess=item.OptimalLevelAccess
                });
            }
            return result;
        }
    }
}
