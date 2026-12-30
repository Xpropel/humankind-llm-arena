#nullable enable
using System;
using System.Linq;
using System.Collections.Generic;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // Snapshot only. A GoTo target is not an itinerary or proof of an earlier order.
    // Display the group atomically. Never replace a roster entry, a prior cue or a diplomacy row.
    internal static string CurrentRouteGuide(EmpireCompleteHumanView view, string? hud = null)
    {
        if (view?.Meta is not {IsAlive: true, WorldSeed: null, SandboxFrame: >= 0, Turn: > 0,
            EmpireIndex: >= 0, EmpireGuid: > 0, WorldWidth: > 0, WorldHeight: > 0, SeatObservationSequence: > 0} m ||
            m.EmpireIndex >= m.NumberOfMajorEmpires || (long)m.WorldWidth * m.WorldHeight > 1000000 ||
            m.CapturedAtUtc == default || string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) || view.UnavailableSections is not {Count: 0} ||
            view.Military is not {OwnArmies: {} own, OwnSquadrons: {} air, VisibleForeignArmies: {} foreign} ||
            own.Count != view.Military.OwnArmiesTotalCount || view.Map is not {HexTilesIncluded: true, ExploredHexTiles: {} map} ||
            map.Any(h => h == null) || ArmyReadinessOptions.Continuing(view) is not {Length: > 0} group ||
            own.Any(a => a.Units == null || a.OwnCondition?.HasGoToAction == false &&
                         (a.OwnCondition.CanFurtherGoToAction == true || a.GoToDestinationTileIndex >= 0 || a.GoToDestinationTurn >= 0)) ||
            air.Any(s => s?.Units == null)) return "";
        var labels = new List<string>();
        var targets = new HashSet<int>();
        foreach (var a in group)
        {
            if (a is not {State: "Idle", IsLocked: false, IsRetreating: false, IsAutoExplore: false,
                GoToDestinationTileIndex: int goal, GoToDestinationTurn: >= 0 and < int.MaxValue,
                OwnCondition: {IsLockedByBattle: false, OwnRosterVerified: true}} ||
                a.ViewerBattleSlot >= 0 || a.NativeBattleIndex >= 0 || goal == a.TileIndex ||
                goal < 0 || goal >= m.WorldWidth * m.WorldHeight ||
                FormationRoster.Select(view, false, a.ArmyGuid) is not {} roster ||
                roster.Units.Length != a.UnitsTotalCount || a.Column != a.TileIndex % m.WorldWidth ||
                a.Row != a.TileIndex / m.WorldWidth || !RouteDisclosure.CurrentCell(view, a.TileIndex) ||
                map.Count(h => h.Column == a.Column && h.Row == a.Row) != 1 ||
                FieldIdentity.Visible(view, a.TileIndex)?.VisibleArmyGuid != a.ArmyGuid ||
                map.Count(h => h.VisibilityState == "LiveVisible" && h.VisibleArmyGuid == a.ArmyGuid) != 1 ||
                own.Any(other => other != a && (other.TileIndex == a.TileIndex ||
                    other.Units.Any(u => u?.UnitGuid is ulong id && roster.Units.Contains(id)))) ||
                air.Any(s => s.Units.Any(u => u?.UnitGuid is ulong id && roster.Units.Contains(id))) ||
                foreign.Any(f => f == null || f.TileIndex == a.TileIndex || f.ArmyGuid == a.ArmyGuid)) return "";
            int x = goal % m.WorldWidth, y = goal / m.WorldWidth;
            if (map.Where(h => h.TileIndex == goal || h.Column == x && h.Row == y).Take(2).ToArray() is not [var cell] ||
                cell.TileIndex != goal || cell.Column != x || cell.Row != y ||
                cell.VisibilityState is not ("LiveVisible" or "ExploredFogged")) return "";
            string label = FormattableString.Invariant($"{a.ArmyGuid}→({x},{y})");
            // A capped HUD may have retained only an abbreviated list of IDs.
            if (hud != null)
            {
                string row = FormattableString.Invariant($"- **Own Army `armyId=\"{a.ArmyGuid}\"`** @ **({a.Column},{a.Row})** ");
                string shown = FormattableString.Invariant($", GoTo=`({x},{y})`");
                int start = hud.IndexOf(row, StringComparison.Ordinal);
                if (start < 0 || start > 0 && hud[start - 1] != '\n' || hud.LastIndexOf(row, StringComparison.Ordinal) != start) return "";
                int end = hud.IndexOf('\n', start);
                if (!hud.AsSpan(start, (end < 0 ? hud.Length : end) - start).Contains(shown, StringComparison.Ordinal)) return "";
            }
            targets.Add(goal);
            labels.Add(label);
        }
        string shared = targets.Count < labels.Count ? " Shared target. Check each army separately." : "";
        string entry = hud == null ? "" : " For army_upkeep continue_routes use the full current group in view_panel(tab=\"military\").";
        string notice = FormattableString.Invariant($"- T{m.Turn} E{m.EmpireIndex} F{m.SandboxFrame} O{m.SeatObservationSequence} active GoTo (army→target) ")+
            string.Join(", ", labels)+". Arrival unconfirmed."+shared+
            " Check progress without reissuing. map_route previews only. move_army gives a new order."+entry;
        return notice.Length <= 480 ? notice : "";
    }

    internal static string AddCurrentRouteGuide(EmpireCompleteHumanView view, string hud, int limit)
    {
        if (hud.Length >= limit || hud.Contains(" active GoTo (army→target) ", StringComparison.Ordinal)) return hud;
        var notice = CurrentRouteGuide(view, hud);
        return notice.Length > 0 && notice.Length < limit-hud.Length ? hud + "\n" + notice : hud;
    }
}
