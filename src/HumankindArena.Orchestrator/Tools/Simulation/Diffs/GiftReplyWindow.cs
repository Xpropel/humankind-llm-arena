using System.Globalization;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A reply names the peer, but carries no gift ID. Check both directions
    // together before applying the existing order, peer and balance checks.
    private static bool SingleFreshGiftReply(EmpireCompleteHumanView before, EmpireCompleteHumanView after, int peer)
    {
        var m = before.Meta;
        var n = after.Meta;
        if (before.EventsAndNotifications?.RecentNotifications is not {} prior ||
            after.EventsAndNotifications?.RecentNotifications is not {} latest ||
            m.BridgeVersion != n.BridgeVersion || m.NumberOfMajorEmpires != n.NumberOfMajorEmpires ||
            !PlayerViewBoundary.SameFrameScope(before, after) || !m.IsAlive || !n.IsAlive ||
            !DiplomaticViewerRules.KnowsMajor(n, peer)) return false;

        // Older DTO-only pairs have neither an observation stamp nor inbox metadata.
        // A partially populated pair must never select this compatibility path.
        static bool Bare(EmpireCompleteHumanView v) =>
            v.Meta.ObservationSequence == null && v.Meta.SeatObservationSequence == null &&
            v.Meta.CapturedAtUtc == default && v.Meta.EmpireGuid == 0 &&
            v.EventsAndNotifications is {NotificationCount:null, NotificationsTruncated:null, UnreadableNotificationCount:null};
        bool bare = Bare(before) && Bare(after);
        // Ready only checks the inbox header and IDs. It never reads battle content.
        if (!bare && (!BattlePin.Ready(before.EventsAndNotifications) || !BattlePin.Ready(after.EventsAndNotifications) ||
            m.EmpireGuid == 0 || m.EmpireGuid != n.EmpireGuid || string.IsNullOrWhiteSpace(m.GameId) ||
            string.IsNullOrWhiteSpace(m.LoadId) || m.CapturedAtUtc == default || n.CapturedAtUtc <= m.CapturedAtUtc ||
            m.SeatObservationSequence is not > 0 || n.SeatObservationSequence is not > 0 ||
            n.SeatObservationSequence <= m.SeatObservationSequence)) return false;

        bool Read(TurnNotificationDto row, out int who)
        {
            who = -1;
            bool yes = row.Category == "GiftAccepted";
            string key = yes ? "EmpireWhoAccepted" : "EmpireWhoRefused";
            string other = yes ? "EmpireWhoRefused" : "EmpireWhoAccepted";
            if (!yes && row.Category != "GiftRefused" || row.DataType != row.Category + "NotificationData" ||
                !SocietyVisibility.BoundNotice(m, row) || row.Fields == null || row.Fields.ContainsKey(other) ||
                row.Payload?.ContainsKey(other) == true || !row.Fields.TryGetValue(key, out string? value) ||
                !int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out who) ||
                value != who.ToString(CultureInfo.InvariantCulture) || who < 0 ||
                who >= m.NumberOfMajorEmpires || who == m.EmpireIndex) return false;
            // These notifications deliberately carry only a partial payload. On the
            // current bridge both projections of the one public empire ID must agree.
            if (row.Payload == null || !row.Payload.TryGetValue(key, out object? raw)) return bare;
            return raw is int id ? id == who :
                raw is JsonElement {ValueKind:JsonValueKind.Number} element && element.TryGetInt32(out int seen) && seen == who;
        }

        var old = new Dictionary<int, TurnNotificationDto>();
        foreach (var row in prior)
            if (row == null || row.NotificationId < 0 || !old.TryAdd(row.NotificationId, row)) return false;
        var ids = new HashSet<int>();
        int count = 0;
        foreach (var row in latest)
        {
            if (row == null || row.NotificationId < 0 || !ids.Add(row.NotificationId)) return false;
            if (row.Category is not ("GiftAccepted" or "GiftRefused") &&
                row.DataType is not ("GiftAcceptedNotificationData" or "GiftRefusedNotificationData")) continue;
            if (!Read(row, out int who)) return false;
            if (old.TryGetValue(row.NotificationId, out var carried))
            {
                if (!Read(carried, out int was) || was != who || carried.Category != row.Category ||
                    carried.FirstSeenTurn != row.FirstSeenTurn || carried.Turn != row.Turn) return false;
                continue;
            }
            if (who != peer) continue;
            if (!row.IsNewThisTurn || row.Turn is int turn && turn != m.Turn || ++count != 1) return false;
        }
        return count == 1;
    }
}
