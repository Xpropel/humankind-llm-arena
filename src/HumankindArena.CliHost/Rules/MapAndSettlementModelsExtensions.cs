#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost
{
    public static class SettlementCompleteStateExtensions
    {
        internal static SettlementCompleteState ForCatalog(this SettlementCompleteState source, List<AvailableConstructionDto> rows)
        {
            var copy=source.ShallowCopy();
            copy.AvailableConstructions=rows;
            return copy;
        }
    }
}
