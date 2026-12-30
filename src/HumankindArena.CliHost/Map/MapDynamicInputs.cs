using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    private static string DepositStateTag(EmpireCompleteHumanView view, ResourceDepositDto? deposit,
        IReadOnlyDictionary<int, HexTileCompleteState> hexes, ref bool? investorScope)
    {
        if (deposit == null ||
            deposit.DepositState is not ("None" or "Destroyed" or "BeingRansacked" or "Disrupted"))
            return string.Empty;
        bool own = BridgeViewerSafetyRules.IsEntityOwnedByViewer(view.Meta.EmpireIndex, deposit.OwnerEmpireIndex);
        if (hexes.TryGetValue(deposit.TileIndex, out var hex))
        {
            if (!IsPlayerHexState(hex.VisibilityState) || hex.Column != deposit.Column || hex.Row != deposit.Row ||
                hex.TerritoryIndex != deposit.TerritoryIndex || (!own && !IsLiveHexState(hex.VisibilityState)))
                return string.Empty;
        }
        else if (view.Map.HexTilesIncluded || !own) return string.Empty;
        string access = own && deposit.ProvidedAccessCount >= 0 ? $",ProvidedAccess={deposit.ProvidedAccessCount}" : "";
        if(own && InactiveExtraction.Map(view,deposit) is {} inactive)access=", "+inactive;
        var q=view.EraAndCulture?.PowerInvestor?.Deposits?.Find(row=>row?.TileIndex==deposit.TileIndex);
        // Only the whole-table scope check is invariant during this one render.
        string quote=q!=null && (investorScope??=PowerInvestorRules.Scoped(view))?", "+InvestmentPanel.Format(view,q):"";
        return $",DepositState={deposit.DepositState}{access}{quote}";
    }

    private static string FormatOverbuildLossSummary(DistrictPlacementOptionDto tile, bool pollutionDisabled = false)
    {
        if (string.IsNullOrWhiteSpace(tile.OverbuiltDistrictDefinitionName))
            return string.Empty;
        var sb = new StringBuilder(128);
        sb.Append($"Overbuilds=`{tile.OverbuiltDistrictDefinitionName}`(LostFims=[{FormatFimsWithStability(tile.OverbuiltDistrictLostFims)}]");
        if (tile.OverbuiltDistrictLostPublicOrderNetExact.HasValue)
            sb.Append($", LostStability={tile.OverbuiltDistrictLostPublicOrderNetExact.Value.ToString("+0.######;-0.######;0", CultureInfo.InvariantCulture)}");
        if (!pollutionDisabled && tile.OverbuiltDistrictLostPollutionNetExact.HasValue)
            sb.Append($", LostPollution={tile.OverbuiltDistrictLostPollutionNetExact.Value.ToString("+0.######;-0.######;0", CultureInfo.InvariantCulture)}");
        if (tile.OverbuiltDistrictLostFortificationBonusExact.HasValue)
            sb.Append($", LostFortBonus={tile.OverbuiltDistrictLostFortificationBonusExact.Value.ToString("0.######", CultureInfo.InvariantCulture)}");
        if (tile.OverbuiltDistrictLostStealthDetectionExact.HasValue)
            sb.Append($", LostStealthDetect={tile.OverbuiltDistrictLostStealthDetectionExact.Value.ToString("0.######", CultureInfo.InvariantCulture)}");
        sb.Append(')');
        return sb.ToString();
    }

    // Only the selected tooltip has request status. Keep native diagnostic codes
    // separate from the primary list and never render arbitrary diagnostic text.
    public static bool ValidPlacementTooltip(DistrictPlacementOptionDto row,int? x,int? y)
    {
        bool gains=row.BreakdownDistrictGain!=null || row.SynergyOnDistrictGain!=null ||
            row.SynergyOnNeighbourGain!=null || row.HasExactEngineBreakdown;
        if (row.BreakdownRequestStatus==null)return !gains && row.BreakdownFailureFlags==null;
        if (row.Column!=x || row.Row!=y)return false;
        if (row.BreakdownRequestStatus!="Completed")
            return !gains && row.BreakdownFailureFlags==null &&
                row.BreakdownRequestStatus is "Stale" or "Timeout" or "DispatchUnavailable" or "RequestFailed" or "Unavailable";
        if (row.BreakdownFailureFlags is null or "None")return row.BreakdownDistrictGain!=null;
        // RequestDistrictPlacementBreakdownFailureFlags from the loaded game protocol.
        return !gains && row.BreakdownFailureFlags is "WrongParameters" or "InvalidPosition" or
            "WrongParameters|InvalidPosition" or "InvalidPosition|WrongParameters";
    }

    // An unavailable breakdown is different from an observed zero. These values have different scopes
    // and may overlap. The evaluation's OverallFims remains the sole source of the net delta.
    public static string FormatPlacementBreakdown(
        DistrictPlacementOptionDto? tile,
        int x,
        int y,
        bool pollutionDisabled = false,
        SettlementCompleteState? settlement = null)
    {
        string label = $"Engine placement tooltip ({x},{y})";
        if (tile?.BreakdownRequestStatus!=null && !ValidPlacementTooltip(tile,x,y))
            return $"{label} unavailable. Recheck the selected site.";
        if (tile?.BreakdownRequestStatus!=null && tile.BreakdownDistrictGain==null)
        {
            string flags=tile.BreakdownFailureFlags is string reason ? $" | Flags={reason}" : "";
            return $"{label} unavailable | status={tile.BreakdownRequestStatus}{flags}";
        }
        if (tile?.Column==x && tile.Row==y && tile.BreakdownDistrictGain!=null &&
            tile.RelocationLoss==null && tile.BreakdownRequestStatus=="Completed")
        {
            var sb = new StringBuilder(256);
            sb.Append($"{label} | DistrictGain=[{FormatFimsWithStability(tile.BreakdownDistrictGain)}]");
            if (tile.SynergyOnDistrictGain != null)
                sb.Append($" | DistrictSynergy=[{FormatFimsWithStability(tile.SynergyOnDistrictGain)}]");
            if (tile.SynergyOnNeighbourGain != null)
                sb.Append($" | NeighbourSynergy=[{FormatFimsWithStability(tile.SynergyOnNeighbourGain)}]");
            if (tile.ExploitationGain != null)
                sb.Append($" | Exploitation=[{FormatFimsWithStability(tile.ExploitationGain)}]");
            string overbuild = FormatOverbuildLossSummary(tile, pollutionDisabled);
            if (overbuild.Length > 0)
                sb.Append($" | {overbuild}");
            if (tile.NativeNetDelta != null)
            {
                sb.Append($" | EngineNetDelta=[{FormatFimsWithStability(tile.NativeNetDelta, alwaysShowStability: true)}]");
                if (tile.NativeExistingSiteFims != null)
                    sb.Append($" | ExistingSite=[{FormatFimsWithStability(tile.NativeExistingSiteFims)}]");
                sb.Append(" (native ValidTile.OverallFims; components above overlap and are NOT summed)");
            }
            else
            {
                sb.Append(" | Net placement delta unavailable: only overlapping component yields exist for this tile, no summed net delta is available in any other tool — do NOT re-query hunting for one, and do NOT sum overlapping components");
            }
            sb.Append(PlacementComponents(tile, pollutionDisabled));
            return sb.ToString();
        }
        if (tile?.RelocationLoss == null || tile.Column != x || tile.Row != y || !tile.HasExactEngineBreakdown)
        {
            bool outpostRelocationApplies = settlement != null
                ? string.Equals(settlement.Status, "Camp", StringComparison.OrdinalIgnoreCase)
                : (tile != null && tile.HasExactEngineBreakdown);
            return outpostRelocationApplies
                ? $"{label} unavailable. OutpostRelocationLoss=Unknown"
                : $"{label} unavailable (live bridge required or site not in valid placement list).";
        }
        return $"{label} | EngineNetDelta=[{FormatFimsWithStability(tile.OverallFims)}]" +
               $" | EmpireGain=[{FormatFimsWithStability(tile.BreakdownEmpireGain)}]" +
               $" | SettlementGain=[{FormatFimsWithStability(tile.BreakdownSettlementGain)}]" +
               $" | DistrictGain=[{FormatFimsWithStability(tile.BreakdownDistrictGain)}]" +
               $" | OutpostRelocationLoss=[{FormatFimsWithStability(tile.RelocationLoss)}]" +
               $" | Exploitation=[{FormatFimsWithStability(tile.ExploitationGain)}]" +
               $" | DistrictSynergy=[{FormatFimsWithStability(tile.SynergyOnDistrictGain)}]" +
               $" | NeighbourSynergy=[{FormatFimsWithStability(tile.SynergyOnNeighbourGain)}]" +
               " (components overlap, use EngineNetDelta directly)" + PlacementComponents(tile, pollutionDisabled);
    }

    // Scope comes from the Bridge. Do not infer the number or direction of invisible neighbours.
    public static string PlacementComponents(DistrictPlacementOptionDto row, bool pollutionDisabled = false)
    {
        var parts = new List<string>();
        if (row.BreakdownDistrictGain == null)
        {
            string overbuild = FormatOverbuildLossSummary(row, pollutionDisabled);
            if (overbuild.Length > 0) parts.Add(overbuild);
        }
        if (row.ExploitationTiles != null)
        {
            foreach (var cell in row.ExploitationTiles)
                parts.Add($"Exploit #{cell.TileIndex} existing={cell.HasExploitationDistrict} " +
                    (cell.RawTerrain!=null ? $"raw terrain [{FormatFimsWithStability(cell.RawTerrain)}]" :
                    $"terrain [{FormatFimsWithStability(cell.PreviousTerrainGains)}] -> [{FormatFimsWithStability(cell.TerrainGains)}]"));
            if (PlacementTerrainEstimate(row) is string estimate)
                parts.Add($"Client terrain estimate [{estimate}] from visible tiles and provider masks, before city and empire modifiers");
        }
        if (row.Synergies != null)
            foreach (var link in row.Synergies)
            {
                if (link.SynergyState == "None" && !HasAnyNonZeroFimsOrStability(link.NewDistrictGains) &&
                    !HasAnyNonZeroFimsOrStability(link.NeighbourGains)) continue;
                parts.Add($"Synergy {link.Direction} #{link.TileIndex} {link.SynergyState} " +
                    $"district [{FormatFimsWithStability(link.NewDistrictGains)}], neighbour [{FormatFimsWithStability(link.NeighbourGains)}]");
            }
        return parts.Count == 0 ? "" : " | Visible components · " + string.Join(" | ", parts);
    }
}
