#nullable disable
using System;
using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // A received entity name is a historical label. Never fill it from today's map,
    // follow a hidden ID, or resolve a name against another seat's ledger.
    public static class NoticeNameScope
    {
        public static string Member(string category)
        {
            switch (category)
            {
                case "PopulationGain": case "PopulationLossMigration": case "PopulationLossStarvation":
                    return "EntityName";
                case "ReligionChanged": case "TenetChosen":
                case "ReligiousConversionStarted": case "ReligiousConversionEnded":
                    return "ReligionName";
                default: return null;
            }
        }

        private static bool Index(TurnNotificationDto n, string key, out int value)
        {
            value = -1;
            return n.Fields.TryGetValue(key, out var text) &&
                int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= 0;
        }

        public static bool Visible(EmpireCompleteHumanView view, TurnNotificationDto n, string key, string text)
        {
            if (key == null || n == null || key != Member(n.Category) || n.Fields == null ||
                n.DataType != n.Category + "NotificationData" || n.PayloadComplete != true ||
                !SocietyVisibility.BoundNotice(view?.Meta, n) || (n.Status != "None" && n.Status != "Read") ||
                string.IsNullOrEmpty(n.Flags) || n.Flags.IndexOf("Obsolete", StringComparison.Ordinal) >= 0 ||
                !NotificationGuard.PlainDescription(text) || text.Trim() != text ||
                text.IndexOfAny(new[]{'|','\u0060','=','\n','\r','\t'}) >= 0) return false;
            if (key == "EntityName")
            {
                if (view.Settlements == null || !n.Fields.TryGetValue("SettlementPosition", out var at)) return false;
                SettlementCompleteState found = null;
                foreach (var city in view.Settlements)
                {
                    if (city == null || city.TileIndex < 0 || city.Column < 0 || city.Row < 0 ||
                        FormattableString.Invariant($"({city.Column},{city.Row}#{city.TileIndex})") != at) continue;
                    if (found != null) return false;
                    found = city;
                }
                return found != null && found.SettlementGuid != 0 && text == found.Name;
            }

            if (view.Religion?.KnownReligions == null) return false;
            ReligionSummaryDto known = null;
            foreach (var item in view.Religion.KnownReligions)
            {
                if (item == null || item.Name != text || item.ReligionIndex < 0) continue;
                if (known != null) return false;
                known = item;
            }
            if (known == null) return false;
            if (n.Category == "ReligionChanged" || n.Category == "TenetChosen")
                return Index(n, "LeaderIndex", out var leader) && leader == known.LeaderEmpireIndex &&
                    DiplomaticViewerRules.KnowsMajor(view.Meta, leader);
            return Index(n, "TerritoryIndex", out var region) &&
                view.Map?.ExploredTerritories?.Exists(t => t != null && t.TerritoryIndex == region) == true;
        }

        // Fields and Payload carry the same scalar. Require both representations
        // when a label is present, including after a JSON round trip.
        public static bool Valid(EmpireCompleteHumanView view, TurnNotificationDto n) =>
            n != null && ValidMember(view, n, "EntityName") && ValidMember(view, n, "ReligionName");

        private static bool ValidMember(EmpireCompleteHumanView view, TurnNotificationDto n, string key)
        {
            if (n.Fields?.ContainsKey(key) != true && n.Payload?.ContainsKey(key) != true) return true;
            return n.Fields != null && n.Payload != null && n.Fields.TryGetValue(key, out var shown) &&
                n.Payload.TryGetValue(key, out var raw) && raw != null && Visible(view, n, key, shown) &&
                string.Equals(shown, Convert.ToString(raw, CultureInfo.InvariantCulture), StringComparison.Ordinal);
        }
    }
}
