using System.Text.Json;

namespace HumankindArena.WebDashboard;

public sealed partial class LiveTelemetryService
{
    // Clocks are evidence, not an instruction to align a spectator map with a player.
    // The global map status may already describe a different turn.
    private sealed record ParityClock(
        string Game, string Load, int? Turn, int? Count, int? Frame, bool HasTime, DateTimeOffset? At)
    {
        private bool Valid(int turn) => Game.Length > 0 && Load.Length > 0 && Turn == turn && Count is > 0 && Frame is >= 0;

        // Reject duplicate JSON keys, including alternate casing. The writer emits
        // a single spelling. Never let a later field replace an earlier identity.
        internal static bool Unique(JsonElement row)
        {
            if (row.ValueKind != JsonValueKind.Object) return false;
            var fields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var field in row.EnumerateObject())
                if (!fields.Add(field.Name)) return false;
            return true;
        }

        private static string Id(JsonElement row, string pascal, string camel) =>
            TryGetProp(row, pascal, camel, out var value) && value.ValueKind == JsonValueKind.String &&
            value.GetString() is { } id && id == id.Trim() ? id : string.Empty;

        // Identity fields are integer DTOs. Do not round a fraction onto another seat or frame.
        private static int? Integer(JsonElement row, string pascal, string camel) =>
            TryGetProp(row, pascal, camel, out var value) && value.ValueKind == JsonValueKind.Number &&
            value.TryGetInt32(out int i) ? i : null;

        internal static int? Index(JsonElement row) => Integer(row, "EmpireIndex", "empireIndex");

        // The two overview rosters include eliminated seats. The set of archived
        // player perspectives can legitimately be smaller than either roster.
        internal bool CompleteRoster(JsonElement overview)
        {
            if (Count is not int count || count is < 1 or > 10 ||
                !TryGetArr(overview, "MajorEmpires", "majorEmpires", out var rows) ||
                rows.GetArrayLength() != count) return false;
            var seats = new HashSet<int>();
            foreach (var row in rows.EnumerateArray())
                if (!Unique(row) || Index(row) is not int id || id < 0 || id >= count || !seats.Add(id))
                    return false;
            return true;
        }

        private bool SameIdentity(ParityClock other) =>
            Game == other.Game && Load == other.Load && Turn == other.Turn && Count == other.Count;

        internal static ParityClock Read(JsonElement row)
        {
            if (!Unique(row)) return new(string.Empty, string.Empty, null, null, null, true, null);
            bool present = TryGetProp(row, "CapturedAtUtc", "capturedAtUtc", out var raw);
            if (!present && row.EnumerateObject().Any(p => p.Name.Equals("CapturedAtUtc", StringComparison.OrdinalIgnoreCase)))
                present = true; // Unsupported casing must not enable legacy comparison.
            DateTimeOffset? at = null;
            if (present && raw.ValueKind == JsonValueKind.String && raw.GetString() is { } text &&
                (text.EndsWith('Z') || text.EndsWith("+00:00", StringComparison.Ordinal)) &&
                raw.TryGetDateTimeOffset(out var value) && value != default && value.Offset == TimeSpan.Zero)
            {
                // System.Text.Json can truncate fractions beyond the .NET tick.
                int point = text.IndexOf('.');
                int end = text.EndsWith('Z') ? text.Length - 1 : text.Length - 6;
                if (point < 0 || end - point <= 8) at = value;
            }
            return new ParityClock(
                Id(row, "GameId", "gameId"), Id(row, "LoadId", "loadId"),
                Integer(row, "Turn", "turn"), Integer(row, "NumberOfMajorEmpires", "numberOfMajorEmpires"),
                Integer(row, "SandboxFrame", "sandboxFrame"), present, at);
        }

        internal static (bool Expected, ParityClock? Start) Opening(DirectoryInfo directory)
        {
            string name = Path.Combine(directory.FullName, "overview_start.json");
            try
            {
                if (!Path.Exists(name)) return (false, null);
                if (!IsSafeRegularFile(name)) return (true, null);
                using var source = new FileStream(name, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (source.Length is <= 0 or > 2 * 1024 * 1024) return (true, null);
                var bytes = new byte[checked((int)source.Length)];
                source.ReadExactly(bytes);
                if (source.ReadByte() != -1) return (true, null);
                using var doc = JsonDocument.Parse(bytes);
                var start = Read(doc.RootElement);
                return (true, start.CompleteRoster(doc.RootElement) ? start : null);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
            {
                return (true, null);
            }
        }

        internal string Alignment(ParityClock seat, (bool Expected, ParityClock? Start) opening, int turn)
        {
            if (!SameIdentity(seat) || !Valid(turn) || !seat.Valid(turn)) return "IdentityMismatch";
            if (!opening.Expected && !HasTime && !seat.HasTime) return "LegacyFrameOnly";
            if (opening.Start is not { } start || At == null || seat.At == null || start.At == null)
                return "UnverifiedClock";
            if (!start.Valid(turn) || !start.SameIdentity(seat)) return "IdentityMismatch";
            if (start.Frame != seat.Frame || start.At != seat.At || Frame < seat.Frame || At < seat.At)
                return "ClockConflict";
            if (Frame > seat.Frame) return At > seat.At ? "LaterSameTurn" : "ClockConflict";
            return At > seat.At ? "LaterSameFrame" : "ExactCapture";
        }
    }

    private static bool CompareSeatMetrics(JsonElement root, GodEmpireMetrics ge, List<object> sYieldIssues)
    {
        bool observed = false;
        TryGetObj(root, "Meta", "meta", out var mObj);
        TryGetObj(root, "Economy", "economy", out var eco);
        TryGetObj(root, "EraAndCulture", "eraAndCulture", out var era);
        TryGetObj(root, "Military", "military", out var mil);

        observed |= CompareFloatMetric("Fame", ge.Fame, ReadJsonNumberPreferExact(mObj, "OwnFameExact", "OwnFame"), sYieldIssues);
        observed |= CompareFloatMetric("MoneyStock", ge.MoneyStock, ReadJsonNumberPreferExact(eco, "MoneyStockExact", "MoneyStock"), sYieldIssues);
        observed |= CompareFloatMetric("MoneyNet", ge.MoneyNet, ReadJsonNumberPreferExact(eco, "MoneyNetExact", "MoneyNet"), sYieldIssues);
        observed |= CompareFloatMetric("InfluenceStock", ge.InfluenceStock, ReadJsonNumberPreferExact(eco, "InfluenceStockExact", "InfluenceStock"), sYieldIssues);
        observed |= CompareFloatMetric("InfluenceNet", ge.InfluenceNet, ReadJsonNumberPreferExact(eco, "InfluenceNetExact", "InfluenceNet"), sYieldIssues);
        observed |= CompareFloatMetric("ResearchNet", ge.ResearchNet, ReadJsonNumberPreferExact(eco, "ResearchNetExact", "ResearchNet"), sYieldIssues);
        observed |= CompareFloatMetric("Stability", ge.Stability, ReadJsonNumber(eco, "Stability", "stability"), sYieldIssues);
        observed |= CompareIntMetric("EraIndex", ge.EraIndex, ReadJsonInt(era, "CurrentEraIndex", "currentEraIndex"), sYieldIssues);

        int? seatCityCount = null;
        if (TryGetArr(root, "Settlements", "settlements", out var settlements))
        {
            int c = 0;
            foreach (var st in settlements.EnumerateArray())
                if (st.ValueKind == JsonValueKind.Object &&
                    string.Equals(ReadJsonString(st, "Status", "status"), "City", StringComparison.OrdinalIgnoreCase))
                    c++;
            seatCityCount = c;
        }
        else if (TryGetObj(eco, "CityCounts", "cityCounts", out var cc))
            seatCityCount = ReadJsonInt(cc, "CityCount", "cityCount");
        else
            seatCityCount = ReadJsonInt(eco, "CityCountingTowardCap", "cityCountingTowardCap");
        observed |= CompareIntMetric("CityCount", ge.CityCount, seatCityCount, sYieldIssues);

        int? seatArmyCount = TryGetArr(mil, "OwnArmies", "ownArmies", out var ownArmiesArr)
            ? ownArmiesArr.GetArrayLength()
            : ReadJsonInt(mil, "OwnArmyCount", "ownArmyCount");
        observed |= CompareIntMetric("ArmyCount", ge.ArmyCount, seatArmyCount, sYieldIssues);
        return observed;
    }
}
