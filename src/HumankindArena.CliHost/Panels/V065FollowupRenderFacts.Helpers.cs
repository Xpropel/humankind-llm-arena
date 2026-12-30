using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>Stateless formatting helpers for <see cref="V065FollowupRenderFacts"/> (zero cross-partial static field dependencies).</summary>
public static partial class V065FollowupRenderFacts
{
    private static string FormatEmpireStabilityEntry(decimal order, string? definitionName, bool compact)
    {
        string stability = $"EmpireStability={order.ToString("0.###", CultureInfo.InvariantCulture)}";
        if (!compact && !string.IsNullOrWhiteSpace(definitionName))
            stability += $"({OfficialEnglishLocalization.FormatDefinitionLabel(null, definitionName)})";
        return stability;
    }

    private static string FormatCapitalSettlementEntry(int capitalSettlementIndex, EmpireCompleteHumanView? view)
    {
        if (view?.Settlements != null)
        {
            SettlementCompleteState? uniqueCapital = null;
            int capitalCount = 0;
            foreach (var settlement in view.Settlements)
            {
                if (settlement != null && settlement.IsCapital && settlement.SettlementGuid > 0UL)
                {
                    uniqueCapital = settlement;
                    capitalCount++;
                    if (capitalCount > 1)
                        break;
                }
            }
            if (capitalCount == 1 && uniqueCapital != null)
            {
                string capName = MapIdentity.Name(uniqueCapital.Name, $"Settlement_{uniqueCapital.SettlementGuid}");
                return $"CapitalSettlement={capName} (`cityId={uniqueCapital.SettlementGuid}`)";
            }
        }
        return $"CapitalSettlement=#{capitalSettlementIndex}";
    }

    public static List<string> BuildBattleReportPanelLines(BattleCompleteState? battle, int viewerEmpireIndex) =>
        BuildBattleReportPanelLines(battle, viewerEmpireIndex, ResolveWorldWidthFromBattle(battle));

    public static List<string> BuildBattleReportPanelLines(BattleCompleteState? battle, EmpireCompleteHumanView? view)
    {
        int viewerEmpireIndex = view?.Meta?.EmpireIndex is int seat && seat >= 0 ? seat : -1;
        int worldWidth = view?.Meta?.WorldWidth is int w && w > 0 ? w : ResolveWorldWidthFromBattle(battle);
        return BuildBattleReportPanelLinesCore(battle, viewerEmpireIndex, worldWidth, view);
    }

    internal static string FormatBattleReportActorLabel(EmpireCompleteHumanView? view, int empireIndex)
    {
        if (empireIndex < 0)
            return "unknown";
        var minor = view?.Diplomacy?.KnownMinorFactions?
            .FirstOrDefault(m => m != null && m.MinorEmpireIndex == empireIndex);
        if (minor==null && view?.Meta is {NumberOfMajorEmpires:>0} m && empireIndex>=m.NumberOfMajorEmpires &&
            (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) ||
             OfficialEnglishLocalization.ParticipantWildlife(view,empireIndex)))
            return OfficialEnglishLocalization.FormatEmpireActorLabel(view,empireIndex);
        bool isMinor = minor != null ||
            (view?.Meta != null && view.Meta.NumberOfMajorEmpires > 0 && empireIndex >= view.Meta.NumberOfMajorEmpires);
        if (isMinor)
        {
            string rawName = minor?.Name?.Trim() ?? string.Empty;
            string minorName = rawName.Length > 0 ? MapIdentity.Name(rawName, string.Empty) : string.Empty;
            return minorName.Length > 0 ? $"Minor#{empireIndex}({minorName})" : $"Minor#{empireIndex}";
        }
        return $"E{empireIndex}";
    }

    internal static string FormatBattleReportRoundSegment(BattleCompleteState battle, BattleReportDto report)
    {
        string? battlePhase = !string.IsNullOrWhiteSpace(report.SimulationBattleState)
            ? report.SimulationBattleState.Trim()
            : battle.BattleState?.Trim();
        bool roundUnknown = report.RoundCount is not int round || !IsKnown(round);
        bool isSiegePrep = roundUnknown &&
            (string.Equals(battlePhase, BattleActionPolicy.StateSiege, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(battlePhase, BattleActionPolicy.StateSiegeContinued, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(battlePhase, "WaitTurn", StringComparison.OrdinalIgnoreCase));
        string maxRoundNote = report.MaximumRoundPerTurn is int maxPerTurn && IsKnown(maxPerTurn)
            ? $" (MaxRoundPerTurn=`{maxPerTurn}`)"
            : string.Empty;
        if (isSiegePrep)
            return $"Siege prep{maxRoundNote}";

        bool isPreTactical = roundUnknown &&
            (string.Equals(battlePhase, BattleActionPolicy.StateConfirmation, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(battlePhase, BattleActionPolicy.StateUnstack, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(battlePhase, BattleActionPolicy.StateUnstackAcknowledge, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(battlePhase, BattleActionPolicy.StateDeployment, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(battlePhase, BattleActionPolicy.StateDeploymentAcknowledge, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(battlePhase, BattleActionPolicy.StateInitialized, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(battlePhase, BattleActionPolicy.StateStart, StringComparison.OrdinalIgnoreCase));
        if (isPreTactical && report.MaximumRoundPerTurn is int preMax && preMax > 0 && IsKnown(preMax))
            return $"Round=`unknown/{preMax}` (pre-tactical)";

        return $"Rounds=`{(report.RoundCount is int knownRound && IsKnown(knownRound) ? Num(knownRound) : "Unknown")}`{maxRoundNote}";
    }

    private static int ResolveWorldWidthFromBattle(BattleCompleteState? battle)
    {
        if (battle == null)
            return 0;
        int resolved = 0;
        static bool TrySample(int tileIndex, int col, int row, ref int width)
        {
            if (tileIndex < 0 || col < 0 || row <= 0 || tileIndex < col)
                return true;
            int delta = tileIndex - col;
            if (delta % row != 0)
                return false;
            int candidate = delta / row;
            if (candidate <= col)
                return false;
            if (width == 0)
                width = candidate;
            else if (width != candidate)
                return false;
            return true;
        }

        if (!TrySample(battle.BattleTileIndex, battle.BattleColumn, battle.BattleRow, ref resolved))
            return 0;
        if (battle.BattleUnits != null)
        {
            foreach (var unit in battle.BattleUnits)
            {
                if (unit == null || !unit.IsVisibleToViewer)
                    continue;
                if (!TrySample(unit.TileIndex, unit.Column, unit.Row, ref resolved))
                    return 0;
            }
        }
        return resolved;
    }

    private static string? FormatBattleReportInitHex(BattleReportDto report, int worldWidth)
    {
        if (worldWidth <= 0)
            return null;
        bool hasAtk = report.AttackerTileIndex >= 0;
        bool hasDef = report.DefenderTileIndex >= 0;
        if (!hasAtk && !hasDef)
            return null;
        if (hasAtk && hasDef)
            return $"InitHex: Atk=({report.AttackerTileIndex % worldWidth},{report.AttackerTileIndex / worldWidth}) Def=({report.DefenderTileIndex % worldWidth},{report.DefenderTileIndex / worldWidth})";
        if (hasAtk)
            return $"InitHex: Atk=({report.AttackerTileIndex % worldWidth},{report.AttackerTileIndex / worldWidth})";
        return $"InitHex: Def=({report.DefenderTileIndex % worldWidth},{report.DefenderTileIndex / worldWidth})";
    }

    private static string FormatTerritoryStatusTagCore(TerritoryCompleteState? territory, int worldWidth)
    {
        if (territory == null)
            return string.Empty;
        var parts = new List<string>(6);
        if (territory.Claimed == true)
            parts.Add("Claimed");
        if (territory.PatrolledByEmpireBits is int patrolMask && patrolMask > 0)
        {
            var patrollers = new List<string>(2);
            for (int bit = 0; bit <= 30; bit++)
            {
                if ((patrolMask & (1 << bit)) != 0)
                    patrollers.Add($"E{bit}");
            }
            if (patrollers.Count > 0)
                parts.Add($"PatrolledBy={string.Join(",", patrollers)}");
        }
        else if (territory.Patrolled == true)
        {
            parts.Add("Patrolled");
        }
        // Unclaimed territories carry the engine's unset default AdministrativeDistrictTileIndex == 0;
        // suppress sentinel AdminCenter@(0,0) unless claimed, owned, or a positive tile index is present.
        if (territory.AdminCenterTileIndex >= 0 && worldWidth > 0 &&
            (territory.Claimed == true || territory.OwnerEmpireIndex >= 0 || territory.AdminCenterTileIndex > 0))
        {
            parts.Add($"AdminCenter@({territory.AdminCenterTileIndex % worldWidth},{territory.AdminCenterTileIndex / worldWidth})");
        }
        if (territory.DemilitarizedByEmpireIndex >= 0)
            parts.Add($"DemilitarizedBy=E{territory.DemilitarizedByEmpireIndex}");
        if (territory.RoundHouseIndex >= 0)
            parts.Add($"RoundHouse=#{territory.RoundHouseIndex}");
        return parts.Count == 0 ? string.Empty : " [" + string.Join(",", parts) + "]";
    }
}
