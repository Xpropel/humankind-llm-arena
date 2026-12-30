#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost
{
    public static class EmpireCompleteHumanViewExtensions
    {
        /// <summary>Display projection for one request. No city slot or per-item
        /// preview is written back to a snapshot shared by concurrent readers.</summary>
        public static EmpireCompleteHumanView ForCatalog(this EmpireCompleteHumanView source, SettlementCompleteState city,List<AvailableConstructionDto> rows)
        {
            int index=source.Settlements.IndexOf(city);
            if (index<0 || rows==null)throw new ArgumentException("Missing city or catalog");
            var copy=source.ShallowCopy();
            copy.Settlements=new List<SettlementCompleteState>(source.Settlements);
            copy.Settlements[index]=city.ForCatalog(rows);
            return copy;
        }
    }
}
