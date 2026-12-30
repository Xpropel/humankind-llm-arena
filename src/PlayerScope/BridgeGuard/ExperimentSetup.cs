#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class HandoffFiles
    {
        public static string ClaimPath(string id)
        {
            if (!ExperimentFiles.ValidId(id)) throw new ArgumentException("Invalid local setup identifier.");
            return Path.Combine(ExperimentFiles.DirectoryPath, id + ".handoff");
        }

        public static bool Matches(this ExperimentStop source, string id,string gameId,string loadId,int start,int count) =>
            ExperimentFiles.ValidId(id) && source.Id == id && !string.IsNullOrWhiteSpace(gameId) && source.GameId == gameId &&
            !string.IsNullOrWhiteSpace(loadId) && source.LoadId == loadId && source.StartTurn == start && source.StartTurn > 0 &&
            source.StopTurn > start && source.SeatCount == count && count >= 2 && count <= 10;
    }

    public static class ExperimentFiles
    {
        public static bool ValidId(string id) =>
            id != null && id.Length == 32 && Guid.TryParseExact(id, "N", out Guid value) && value != Guid.Empty;

        public static string DirectoryPath => Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "HumankindLLMArena", "Operator");

        public static string PathFor(string id)
        {
            if (!ValidId(id)) throw new ArgumentException("Invalid local setup identifier.");
            return Path.Combine(DirectoryPath, id + ".pending.json");
        }

        public static bool Matches(this ExperimentSetup source, string id, string title, int sourceTurn, long now)
        {
            if (!ValidId(id) || source.Id != id || source.SourceTitle != title || source.SourceTurn != sourceTurn ||
                (title == "" ? sourceTurn != -1 : sourceTurn < 0 || !IsSource(title)) ||
                source.SeatCount < 2 || source.SeatCount > 10 || source.TargetTurn < Math.Max(1,sourceTurn) ||
                source.ExpiresUtcTicks < now || source.ExpiresUtcTicks > now + TimeSpan.TicksPerMinute*10 ||
                source.InputTurns == null || !source.InputTurns.SequenceEqual(source.InputTurns.Distinct().OrderBy(t=>t)) ||
                source.InputTurns.Any(t=>t < Math.Max(1,sourceTurn) || t>=source.TargetTurn) ||
                source.Stocks == null || source.Stocks.Count > source.SeatCount) return false;
            var seen = new HashSet<int>();
            foreach (var r in source.Stocks)
                if (r == null || r.Seat < 0 || r.Seat >= source.SeatCount || !seen.Add(r.Seat) ||
                    r.Money == null && r.Influence == null || !ValidStock(r.Money) || !ValidStock(r.Influence)) return false;
            return true;
        }

        // This engine stores a signed Int32 in thousandths. The plugin verifies the installed
        // scale and checks the raw value of each property, including debts and fractional balances.
        // Plans may be edited without a running game. The live operator checks the
        // actual game scale before applying any of the requested balances.
        public static bool ValidStock(decimal? n,int? scale=null)
        {
            if (!n.HasValue)return true;
            if (scale<=0 || n.Value<=int.MinValue || n.Value>=int.MaxValue)return false;
            if (!scale.HasValue)return true;
            decimal raw=n.Value*scale.Value;
            return raw>int.MinValue && raw<int.MaxValue && raw==decimal.Truncate(raw);
        }

        public static bool IsSource(string title) =>
            !string.IsNullOrWhiteSpace(title) && title.Length <= 128 && title == title.Trim() &&
            title != "." && title != ".." && !title.EndsWith(".",StringComparison.Ordinal) &&
            !title.Any(ch => char.IsControl(ch) || "<>:\"/\\|?*".Contains(ch));

        public static bool IsNewSaveTitle(string title)
        {
            if (!IsSource(title) || title.Length > 64 ||
                !Regex.IsMatch(title, @"^[\p{L}\p{Nd}][\p{L}\p{Nd} _-]*\z", RegexOptions.CultureInvariant)) return false;
            return !Regex.IsMatch(title, @"^(?:auto[ _-]?save|quick[ _-]?save|initial[ _-]?save|(?:con|prn|aux|nul|com[1-9]|lpt[1-9])$)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
    }
}
