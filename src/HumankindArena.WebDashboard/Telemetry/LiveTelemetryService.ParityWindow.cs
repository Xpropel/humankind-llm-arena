using System.Security.Cryptography;
using System.Text.Json;

namespace HumankindArena.WebDashboard;

public sealed partial class LiveTelemetryService
{
    // Keep the legacy metric reader and tolerances. Eligibility is decided separately.
    private static void ReadParityMetrics(JsonElement ov, Dictionary<int, GodEmpireMetrics> godEmpires)
    {
        if (TryGetArr(ov, "MajorEmpires", "majorEmpires", out var majors))
        {
            foreach (var emp in majors.EnumerateArray())
            {
                if (emp.ValueKind != JsonValueKind.Object) continue;
                int? idx = ParityClock.Index(emp);
                if (!idx.HasValue || idx.Value is < 0 or >= 10) continue;
                if (godEmpires.ContainsKey(idx.Value)) throw new InvalidDataException("Ambiguous spectator seat.");
                godEmpires[idx.Value] = new GodEmpireMetrics(
                    ReadJsonNumberPreferExact(emp, "FameExact", "Fame"),
                    ReadJsonNumberPreferExact(emp, "MoneyStockExact", "MoneyStock"),
                    ReadJsonNumberPreferExact(emp, "MoneyNetExact", "MoneyNet"),
                    ReadJsonNumberPreferExact(emp, "InfluenceStockExact", "InfluenceStock"),
                    ReadJsonNumberPreferExact(emp, "InfluenceNetExact", "InfluenceNet"),
                    ReadJsonNumberPreferExact(emp, "ResearchNetExact", "ResearchNet"),
                    ReadJsonNumber(emp, "Stability", "stability"),
                    ReadJsonInt(emp, "EraIndex", "eraIndex"),
                    ReadJsonInt(emp, "CityCount", "cityCount"),
                    ReadJsonInt(emp, "ArmyCount", "armyCount"));
            }
        }
    }

    // A missing window uses the original reader. A damaged window never does.
    // Each payload is bounded, hashed and parsed once. Retain no spectator document.
    private sealed class ParityWindow
    {
        private const string SummaryName = "god_view_summary.json.gz";
        private const string GridName = "god_view_full_hexes.json.gz";

        private sealed record Stamp(int Frame, DateTimeOffset At)
        {
            internal bool Allows(Stamp next) =>
                Frame <= next.Frame && (Frame == next.Frame ? At <= next.At : At < next.At);
        }

        private sealed record World(string Game, string Load, int Turn, int Count,
            int Width, int Height, bool Wrap, int? Seed, string Version);

        private sealed record Header(ParityClock Clock, World Identity, int Living)
        {
            internal bool Allows(Header next) =>
                Identity == next.Identity && (next.Living & ~Living) == 0 &&
                (Clock.At != next.Clock.At || Living == next.Living);

            internal bool Matches(JsonElement meta, ParityClock clock, int seat)
            {
                // The opening archive may contain only a subset of the controlled seats.
                // The spectator projections are checked separately for all major empires.
                if (!ParityClock.Unique(meta) || clock != Clock || ParityClock.Index(meta) != seat ||
                    seat < 0 || seat >= Identity.Count || Boolean(meta, "IsAlive") != ((Living & (1 << seat)) != 0) ||
                    Number(meta, "WorldWidth") != Identity.Width || Number(meta, "WorldHeight") != Identity.Height ||
                    Boolean(meta, "WorldWrap") != Identity.Wrap) return false;
                if (TryGetProp(meta, "WorldSeed", "worldSeed", out var seed) && seed.ValueKind != JsonValueKind.Null) return false;
                return !TryGetProp(meta, "BridgeVersion", "bridgeVersion", out var raw) || raw.ValueKind == JsonValueKind.Null ||
                    raw.ValueKind == JsonValueKind.String && (raw.GetString() == "" || raw.GetString() == Identity.Version);
            }
        }

        private Header? Player { get; init; }
        internal bool Verified => Player != null;
        internal ParityClock? Spectator { get; private init; }

        private static InvalidDataException Invalid() => new("Invalid observer window.");

        private static JsonElement Field(JsonElement row, string name) =>
            row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out var value) ? value : throw Invalid();

        private static int Number(JsonElement row, string name) =>
            Field(row, name) is { ValueKind: JsonValueKind.Number } value &&
            value.TryGetInt32(out int number) ? number : throw Invalid();

        private static bool Boolean(JsonElement row, string name) => Field(row, name).ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw Invalid()
        };

        private static string Text(JsonElement row, string name) =>
            Field(row, name) is { ValueKind: JsonValueKind.String } value && value.GetString() is { Length: > 0 } s &&
            s == s.Trim() ? s : throw Invalid();

        private static void Shape(JsonElement row, params string[] keys)
        {
            if (!ParityClock.Unique(row) || row.EnumerateObject().Count() != keys.Length ||
                keys.Any(k => !row.TryGetProperty(k, out _))) throw Invalid();
        }

        private static Stamp ReadStamp(JsonElement row, byte[]? payload = null)
        {
            if (payload == null) Shape(row, "SandboxFrame", "CapturedAtUtc");
            else
            {
                Shape(row, "SandboxFrame", "CapturedAtUtc", "Sha256");
                if (Text(row, "Sha256") != Convert.ToHexString(SHA256.HashData(payload))) throw Invalid();
            }
            var clock = ParityClock.Read(row);
            if (clock.Frame is not int frame || frame < 0 || clock.At is not DateTimeOffset at) throw Invalid();
            return new(frame, at);
        }

        private static bool Present(string path)
        {
            // Only an absent entry permits a legacy recording. A failed lookup, wrong
            // spelling or an entry that disappears during inspection is unverified.
            var parent = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(parent)) throw Invalid();
            var leaf = Path.GetFileName(path);
            var options = new EnumerationOptions
            {
                IgnoreInaccessible = false,
                AttributesToSkip = 0,
                MatchType = MatchType.Simple,
                MatchCasing = MatchCasing.CaseInsensitive
            };
            var entries = Directory.EnumerateFileSystemEntries(parent, leaf, options).Take(2).ToArray();
            if (entries.Length == 0) return false;
            if (entries.Length != 1 || !string.Equals(Path.GetFileName(entries[0]), leaf, StringComparison.Ordinal))
                throw Invalid();
            var flags = File.GetAttributes(entries[0]);
            if ((flags & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0) throw Invalid();
            return true;
        }

        private static byte[] Bounded(string name, int limit)
        {
            if (!IsSafeRegularFile(name)) throw Invalid();
            using var file = new FileStream(name, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (file.Length <= 0 || file.Length > limit) throw Invalid();
            var bytes = new byte[(int)file.Length];
            file.ReadExactly(bytes);
            if (file.ReadByte() != -1) throw Invalid();
            return bytes;
        }

        private static Header VerifyOverview(JsonElement overview, int turn, Stamp stamp)
        {
            var clock = ParityClock.Read(overview);
            if (clock.Game.Length == 0 || clock.Load.Length == 0 || clock.Turn != turn ||
                clock.Frame != stamp.Frame || clock.At != stamp.At || !clock.CompleteRoster(overview) ||
                clock.Count is not int count || !Boolean(overview, "IsInGame")) throw Invalid();
            int width = Number(overview, "WorldWidth"), height = Number(overview, "WorldHeight");
            if (width <= 0 || height <= 0 || (long)width * height > int.MaxValue) throw Invalid();
            int? seed = Field(overview, "WorldSeed").ValueKind == JsonValueKind.Null ? null : Number(overview, "WorldSeed");
            var world = new World(clock.Game, clock.Load, turn, count, width, height,
                Boolean(overview, "WorldWrap"), seed, Text(overview, "PluginVersion"));
            int living = 0;
            var list = Field(overview, "MajorEmpires");
            if (list.ValueKind != JsonValueKind.Array) throw Invalid();
            foreach (var entry in list.EnumerateArray())
                if (Boolean(entry, "IsAlive")) living |= 1 << Number(entry, "EmpireIndex");
            return new(clock, world, living);
        }

        // Check the archive writer's grid shape without deserializing a second map.
        private static void VerifyGrid(JsonElement root, JsonElement tiles, int width)
        {
            var regions = Field(root, "AllTerritories");
            if (regions.ValueKind != JsonValueKind.Array ||
                Field(root, "AllCuriosities").ValueKind != JsonValueKind.Array) throw Invalid();
            foreach (var region in regions.EnumerateArray())
                if (region.ValueKind != JsonValueKind.Object ||
                    region.TryGetProperty("ExploredResourceDeposits", out var deposits) &&
                    deposits.ValueKind != JsonValueKind.Null && (deposits.ValueKind != JsonValueKind.Array ||
                    deposits.EnumerateArray().Any(d => d.ValueKind != JsonValueKind.Object))) throw Invalid();
            if (root.TryGetProperty("DiagnosticsWarnings", out var warnings) && warnings.ValueKind != JsonValueKind.Null &&
                (warnings.ValueKind != JsonValueKind.Array || warnings.EnumerateArray().Any(w =>
                    w.ValueKind != JsonValueKind.Null && (w.ValueKind != JsonValueKind.String ||
                    w.GetString()!.StartsWith("GodView.AllTerritories:", StringComparison.Ordinal))))) throw Invalid();
            var seen = new bool[tiles.GetArrayLength()];
            foreach (var tile in tiles.EnumerateArray())
            {
                int id = Number(tile, "TileIndex");
                if (id < 0 || id >= seen.Length || seen[id] || Number(tile, "Column") != id % width ||
                    Number(tile, "Row") != id / width || Text(tile, "VisibilityState") != "GodOmniscient") throw Invalid();
                seen[id] = true;
            }
        }

        private static void VerifyProjections(JsonElement root, bool full, Header sample)
        {
            var views = Field(root, "MajorEmpireViews");
            var tiles = Field(root, "AllGodHexTiles");
            var game = sample.Identity;
            if (Boolean(root, "HexTilesIncluded") != full || views.ValueKind != JsonValueKind.Array ||
                views.GetArrayLength() != game.Count || tiles.ValueKind != JsonValueKind.Array ||
                tiles.GetArrayLength() != (full ? game.Width * game.Height : 0)) throw Invalid();
            if (full) VerifyGrid(root, tiles, game.Width);
            var seen = new HashSet<int>();
            foreach (var view in views.EnumerateArray())
            {
                var meta = Field(view, "Meta");
                int index = Number(meta, "EmpireIndex");
                if (!ParityClock.Unique(view) || !seen.Add(index) ||
                    !sample.Matches(meta, ParityClock.Read(meta), index)) throw Invalid();
                if (!full && view.TryGetProperty("Map", out var map) && map.ValueKind != JsonValueKind.Null &&
                    (!ParityClock.Unique(map) || Boolean(map, "HexTilesIncluded") ||
                     Field(map, "ExploredHexTiles").ValueKind != JsonValueKind.Array ||
                     Field(map, "ExploredHexTiles").GetArrayLength() != 0)) throw Invalid();
            }
        }

        private static Header? Observer(string path, int turn, JsonElement reference, bool grid,
            Dictionary<int, GodEmpireMetrics>? metrics, ref Stamp lower)
        {
            bool exists = Present(path);
            if (reference.ValueKind == JsonValueKind.Null)
            {
                if (exists) throw Invalid();
                return null;
            }
            if (!exists) throw Invalid();
            byte[] bytes = ReadGzipFileBytesBounded(path, grid ? MaxGzipFullViewBytes : MaxGzipSummaryBytes);
            var stamp = ReadStamp(reference, bytes);
            if (!lower.Allows(stamp)) throw Invalid();
            using var doc = JsonDocument.Parse(bytes);
            if (!ParityClock.Unique(doc.RootElement)) throw Invalid();
            var overview = Field(doc.RootElement, "Overview");
            var sample = VerifyOverview(overview, turn, stamp);
            VerifyProjections(doc.RootElement, grid, sample);
            if (metrics != null) ReadParityMetrics(overview, metrics);
            lower = stamp;
            return sample;
        }

        internal static ParityWindow? Read(DirectoryInfo dir, int turn, string? selected,
            Dictionary<int, GodEmpireMetrics> metrics)
        {
            try
            {
                string FileAt(string fileName) => Path.Combine(dir.FullName, fileName);
                string name = FileAt("observer_window.json");
                if (!Present(name)) return null;
                using var window = JsonDocument.Parse(Bounded(name, 4096));
                var root = window.RootElement;
                Shape(root, "Schema", "Mode", "Turn", "Basis", "Summary", "Grid", "Player");
                if (Number(root, "Schema") != 1 || Text(root, "Mode") != "BeforePlayerOpening" ||
                    Number(root, "Turn") != turn) throw Invalid();
                var lower = ReadStamp(Field(root, "Basis"));

                // Validate both declared files even when the report uses only the summary.
                var summary = Observer(FileAt(SummaryName), turn, Field(root, "Summary"), false, metrics, ref lower);
                var grid = Observer(FileAt(GridName), turn, Field(root, "Grid"), true,
                    summary == null ? metrics : null, ref lower);
                var bytes = Bounded(FileAt("overview_start.json"), 2 * 1024 * 1024);
                var last = ReadStamp(Field(root, "Player"), bytes);
                if (!lower.Allows(last)) throw Invalid();
                using var opening = JsonDocument.Parse(bytes);
                var player = VerifyOverview(opening.RootElement, turn, last);
                if (selected != (summary != null ? SummaryName : grid != null ? GridName : null) ||
                    summary != null && !summary.Allows(grid ?? player) || grid != null && !grid.Allows(player))
                    throw Invalid();
                return new ParityWindow { Player = player, Spectator = (summary ?? grid)?.Clock };
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
                JsonException or System.Security.SecurityException)
            {
                metrics.Clear();
                return new ParityWindow();
            }
        }

        internal string Alignment(JsonElement meta, ParityClock seat, int seatIndex)
        {
            if (Player == null) return "UnverifiedWindow";
            if (seat.Frame == null || seat.At == null) return "UnverifiedClock";
            if (seat.Frame != Player.Clock.Frame || seat.At != Player.Clock.At) return "ClockConflict";
            try
            {
                if (!Player.Matches(meta, seat, seatIndex)) return "IdentityMismatch";
            }
            catch (InvalidDataException) { return "IdentityMismatch"; }
            if (Spectator == null) return "NoSpectator";
            if (Spectator.Frame < seat.Frame) return "EarlierSameTurn";
            return Spectator.At < seat.At ? "EarlierSameFrame" : "ExactCapture";
        }
    }
}
