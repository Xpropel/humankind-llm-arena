using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    // The map lens can read a different observation from the next tool in the same turn.
    // Keep the seat-local clock on this page. Never derive occupancy from a missing flag.
    private static void AppendTerritorySight(StringBuilder sb, EmpireCompleteHumanView view,
        TerritoryCompleteState territory, List<HexTileCompleteState> built, bool observedCity)
    {
        if (view.Meta is not { IsAlive: true, WorldSeed: null, Turn: > 0, EmpireIndex: >= 0,
                SandboxFrame: >= 0, SeatObservationSequence: > 0 } m ||
            m.EmpireIndex >= m.NumberOfMajorEmpires || m.CapturedAtUtc == default ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            !view.Map.HexTilesIncluded || view.UnavailableSections is not { Count: 0 })
        {
            sb.AppendLine("- Incomplete map observation. Refresh map_hex before targeting.");
            return;
        }

        sb.AppendLine(FormattableString.Invariant(
            $"- [Map read T{m.Turn} E{m.EmpireIndex} F{m.SandboxFrame} SeatObsSeq={m.SeatObservationSequence}] Sight applies only to this read. Borders can remain known in fog. Recheck map_hex before targeting."));
        if (territory.OwnerEmpireIndex is not int owner || owner < 0 || owner == m.EmpireIndex ||
            !ViewerMapProjection.KnowsOwner(view, owner)) return;

        if (observedCity && territory.SettlementStatus == "City")
        {
            var plaza = built.FirstOrDefault(h => h.TileIndex == territory.SettlementCenterTileIndex &&
                h.VisibilityState == "LiveVisible" && h.DistrictName == "Extension_Base_CityCenter");
            string where = plaza == null ? "" : $" Main Plaza `({plaza.Column},{plaza.Row})`.";
            sb.AppendLine($"- **Combat Target Reference**:{where} `battle_preview(armyId, targetCityId=\"{territory.SettlementGuid}\")` checks the main borough only.");
        }

        if (territory.SettlementStatus is "Camp" or "BeingSettled" ||
            !built.Any(h => h.VisibilityState == "LiveVisible" &&
                !h.DistrictName.Contains("CampCenter", StringComparison.OrdinalIgnoreCase))) return;
        sb.AppendLine("- Use battle_preview with `targetX=<x>, targetY=<y>` for one visible target. If an army and district overlap, select one visible `targetArmyId` or `targetDistrictId` instead. A missing army marker does not prove the tile is empty.");
    }
}
