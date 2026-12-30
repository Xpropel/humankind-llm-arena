using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunParityObservation294Tests(Action<string,Action> run)
    {
        // The WebDashboard assembly reads only this test's temporary archive.
        // Its constructor validates a loopback URI. The parity reader makes no HTTP request.
        static Type Dashboard()
        {
            const string project = "HumankindArena.WebDashboard";
            foreach (string configuration in new[] { "Release", "Debug" })
            {
                string path = Path.Combine(TestProjectRoot, "src", project, "bin", configuration, "net8.0", project + ".dll");
                if (File.Exists(path))
                    return Assembly.LoadFrom(path).GetType(project + ".LiveTelemetryService", throwOnError: true)!;
            }
            throw new FileNotFoundException("Build the matching dashboard through the protected entry point first.");
        }

        static void Gzip(string path, JsonObject value, bool duplicateLoad = false)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var zipped = new GZipStream(file, CompressionLevel.Fastest);
            if (!duplicateLoad) JsonSerializer.Serialize(zipped, value);
            else
            {
                // JsonObject cannot represent two identically spelled keys.
                const string key = "\"LoadId\":";
                string json = value.ToJsonString().Replace(key, key + "\"conflicting\"," + key, StringComparison.Ordinal);
                zipped.Write(System.Text.Encoding.UTF8.GetBytes(json));
            }
        }

        static string Time(int turn, int offset = 0) =>
            DateTimeOffset.UnixEpoch.AddDays(turn).AddTicks(1 + offset).ToString("O", CultureInfo.InvariantCulture);

        static JsonObject Identity(int turn) => new()
        {
            ["GameId"] = "synthetic-game", ["LoadId"] = "synthetic-load",
            ["Turn"] = turn, ["NumberOfMajorEmpires"] = 2, ["SandboxFrame"] = 100,
            ["CapturedAtUtc"] = Time(turn)
        };

        static JsonObject Overview(int turn)
        {
            var row = Identity(turn);
            row["IsInGame"] = true;
            row["WorldSeed"] = 345678901;
            row["MajorEmpires"] = new JsonArray
            {
                new JsonObject { ["EmpireIndex"] = 0, ["IsAlive"] = true, ["FameExact"] = 30m, ["MoneyStockExact"] = 15m },
                new JsonObject { ["EmpireIndex"] = 1, ["IsAlive"] = true, ["FameExact"] = 90m, ["MoneyStockExact"] = 65m }
            };
            return row;
        }

        static JsonObject Seat(int turn, int index, bool fog)
        {
            var meta = Identity(turn);
            meta["EmpireIndex"] = index;
            meta["IsAlive"] = true;
            meta["OwnFameExact"] = index == 0 ? 30m : 90m;
            var row = JsonSerializer.SerializeToNode(new
            {
                Economy = new { MoneyStockExact = index == 0 ? 15m : 65m },
                Map = new { HexTilesIncluded = true, ExploredHexTiles = new[]
                    { new { TileIndex = 1, VisibilityState = fog ? "ExploredFogged" : "LiveVisible" } } },
                Military = new { VisibleForeignArmies = new[] { new { OwnerEmpireIndex = 1 - index, TileIndex = 1 } } },
                IncomingTelegrams = new[] { new { SenderEmpireIndex = 1 - index, RecipientEmpireIndex = index,
                    IsPublicBroadcast = false, Message = "synthetic-message-body" } }
            })!.AsObject();
            row["Meta"] = meta;
            return row;
        }

        static void Camel(JsonObject row, string key)
        {
            var value = row[key];
            row.Remove(key);
            row[char.ToLowerInvariant(key[0]) + key[1..]] = value;
        }

        static void WriteTurn(string runDir, int turn, string mode, bool alias = false)
        {
            string folder = Path.Combine(runDir, "turns", alias ? "turn_1" : FormattableString.Invariant($"turn_{turn:D4}"));
            Directory.CreateDirectory(folder);
            var opening = Overview(turn);
            var god = Overview(turn);
            var player = Seat(turn, 0, mode is "late-fog" or "no-spectator-fog" or "exact-fog");
            var meta = player["Meta"]!.AsObject();
            bool legacy = mode is "legacy" or "legacy-drift" or "legacy-partial";
            if (legacy)
            {
                god.Remove("CapturedAtUtc");
                meta.Remove("CapturedAtUtc");
            }
            // Make stale comparisons detectable even if the implementation merely hides the frame issue.
            if (!mode.StartsWith("id-", StringComparison.Ordinal) &&
                mode is not ("exact" or "exact-fog" or "late-equal" or "two-seats" or "legacy" or "legacy-partial"))
                god["MajorEmpires"]![0]!["FameExact"] = 54m;
            switch (mode)
            {
                case "late":
                case "late-equal":
                case "late-fog":
                case "full-late":
                    god["SandboxFrame"] = 103;
                    god["CapturedAtUtc"] = Time(turn, 5);
                    break;
                case "tick": god["CapturedAtUtc"] = Time(turn, 1); break;
                case "reversed": god["SandboxFrame"] = 103; god["CapturedAtUtc"] = Time(turn, -1); break;
                case "different-load": god["LoadId"] = "other-load"; break;
                case "different-game": god["GameId"] = "other-game"; break;
                case "different-turn": god["Turn"] = turn + 1; break;
                case "different-count": god["NumberOfMajorEmpires"] = 3; break;
                case "opening-load": opening["LoadId"] = "other-load"; break;
                case "opening-frame": opening["SandboxFrame"] = 99; break;
                case "opening-time": opening["CapturedAtUtc"] = Time(turn, -1); break;
                case "seat-time": meta["CapturedAtUtc"] = Time(turn, 1); break;
                case "seat-index": meta["EmpireIndex"] = 1; break;
                case "missing-opening-time": opening.Remove("CapturedAtUtc"); break;
                case "missing-seat-time": meta.Remove("CapturedAtUtc"); break;
                case "missing-spectator-time": god.Remove("CapturedAtUtc"); break;
                case "malformed-time": god["CapturedAtUtc"] = "invalid"; break;
                case "null-time": god["CapturedAtUtc"] = null; break;
                case "missing-frame": god.Remove("SandboxFrame"); break;
                case "missing-seat-row": god["MajorEmpires"]!.AsArray().RemoveAt(0); break;
                case "no-seat-metrics":
                    god["MajorEmpires"]![0]!.AsObject().Remove("FameExact");
                    god["MajorEmpires"]![0]!.AsObject().Remove("MoneyStockExact");
                    break;
                case "legacy-drift": meta["SandboxFrame"] = 103; break;
                case "legacy-partial":
                case "id-missing-other": god["MajorEmpires"]!.AsArray().RemoveAt(1); break;
                case "id-missing-opening-other": opening["MajorEmpires"]!.AsArray().RemoveAt(1); break;
                case "id-opening-duplicate": opening["MajorEmpires"]![1]!["EmpireIndex"] = 0; break;
                case "id-duplicate": god["MajorEmpires"]![1]!["EmpireIndex"] = 0; break;
                case "id-outside": god["MajorEmpires"]![1]!["EmpireIndex"] = 2; break;
                case "id-outside-player":
                    meta["EmpireIndex"] = 2;
                    god["MajorEmpires"]![0]!["EmpireIndex"] = 2;
                    break;
                case "id-missing-index": god["MajorEmpires"]![1]!.AsObject().Remove("EmpireIndex"); break;
                case "id-null": god["MajorEmpires"]![1] = null; break;
                case "id-extra": god["MajorEmpires"]!.AsArray().Add(new JsonObject { ["EmpireIndex"] = 2 }); break;
                case "id-seat-fraction": meta["EmpireIndex"] = 0.4m; break;
                case "id-opening-fraction": opening["SandboxFrame"] = 100.4m; break;
                case "id-frame-fraction": god["SandboxFrame"] = 100.4m; break;
                case "id-turn-fraction": meta["Turn"] = turn + 0.4m; break;
                case "id-count-fraction": opening["NumberOfMajorEmpires"] = 2.4m; break;
                case "id-index-fraction": god["MajorEmpires"]![0]!["EmpireIndex"] = 0.4m; break;
                case "id-index-string": opening["MajorEmpires"]![1]!["EmpireIndex"] = "1"; break;
                case "id-padded": meta["LoadId"] = " synthetic-load"; break;
                case "id-seat-alias": meta["empireIndex"] = 1; break;
                case "id-roster-alias": god["MajorEmpires"]![1]!["empireIndex"] = 0; break;
                case "id-opening-alias": opening["loadId"] = "other-load"; break;
                case "id-utc-alias": god["capturedAtUtc"] = Time(turn, 1); break;
                case "id-meta-alias": player["meta"] = meta.DeepClone(); break;
                case "id-clock-precision": god["CapturedAtUtc"] = Time(turn).Insert(27, "9"); break;
                case "id-camel":
                    Camel(meta, "EmpireIndex");
                    Camel(player, "Meta");
                    Camel(opening, "CapturedAtUtc");
                    Camel(god["MajorEmpires"]![0]!.AsObject(), "EmpireIndex");
                    Camel(god, "MajorEmpires");
                    break;
                case "id-reordered":
                    god["MajorEmpires"]![1]!["IsAlive"] = false;
                    opening["MajorEmpires"]![1]!["IsAlive"] = false;
                    var rows = god["MajorEmpires"]!.AsArray();
                    god["MajorEmpires"] = new JsonArray(rows[1]!.DeepClone(), rows[0]!.DeepClone());
                    break;
                case "id-tolerance": god["MajorEmpires"]![0]!["FameExact"] = 30.04m; break;
            }
            if (!legacy && mode != "missing-opening")
                File.WriteAllText(Path.Combine(folder, "overview_start.json"), opening.ToJsonString());
            if (mode is not ("no-spectator" or "no-spectator-fog"))
            {
                bool full = mode == "full-late";
                var wrapper = new JsonObject { ["Overview"] = god, ["HexTilesIncluded"] = full };
                if (mode == "id-overview-alias") wrapper["overview"] = god.DeepClone();
                if (mode == "id-camel") Camel(wrapper, "Overview");
                Gzip(Path.Combine(folder, full ? "god_view_full_hexes.json.gz" : "god_view_summary.json.gz"),
                    wrapper, mode == "id-god-repeat");
            }
            if (mode != "no-seat")
                Gzip(Path.Combine(folder, mode == "id-outside-player" ? "empire_2" : "empire_0", "human_view.json.gz"),
                    player, mode == "id-player-repeat");
            if (mode == "id-seat-dir")
                Gzip(Path.Combine(folder, "empire_00", "human_view.json.gz"), Seat(turn, 0, true));
            if (mode == "two-seats")
            {
                var second = Seat(turn, 1, false);
                second["Meta"]!["CapturedAtUtc"] = Time(turn, 1);
                second["Meta"]!["OwnFameExact"] = 30m;
                Gzip(Path.Combine(folder, "empire_1", "human_view.json.gz"), second);
            }
        }

        static JsonElement Report(string mode, int? seat = null, int? limit = null, Action<string>? writeWindow = null)
        {
            const string runId = "parity_synthetic";
            var root = Directory.CreateTempSubdirectory("parity294-");
            try
            {
                string folder = Path.Combine(root.FullName, runId);
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "match_manifest.json"), JsonSerializer.Serialize(new
                {
                    Status = "Completed", GameId = "synthetic-game", LastLoadId = "synthetic-load"
                }));
                if (writeWindow != null) writeWindow(folder);
                else if (mode != "empty") WriteTurn(folder, 1, mode == "mixed" ? "exact" : mode);
                if (mode == "mixed") WriteTurn(folder, 2, "no-spectator");
                if (mode == "id-turn-dir") WriteTurn(folder, 1, mode, alias: true);

                var type = Dashboard();
                using var service = (IDisposable)Activator.CreateInstance(type,
                    new object?[] { root.FullName, "http://localhost/" })!;
                var method = type.GetMethod("TryBuildParityReport", BindingFlags.Public | BindingFlags.Instance)!;
                object?[] args = { runId, null, seat, limit, null, null, 0 };
                Assert(method.Invoke(service, args) is true && args[6] is 200 && args[5] == null && args[4] != null,
                    "The parity reader rejected the synthetic archive.");
                var result = JsonSerializer.SerializeToElement(args[4]);
                string encoded = result.GetRawText();
                Assert(!encoded.Contains("WorldSeed", StringComparison.OrdinalIgnoreCase) &&
                    !encoded.Contains("345678901", StringComparison.Ordinal) &&
                    !encoded.Contains("synthetic-message-body", StringComparison.Ordinal),
                    "The clock diagnostic included a private payload.");
                return result;
            }
            finally { root.Delete(recursive: true); }
        }

        RunParityWindow295Tests(run, (write, seat) => Report("window", seat, writeWindow: write));

        static JsonElement Row(JsonElement result, int turn = 1, int seat = 0) =>
            result.GetProperty("turns").EnumerateArray().Single(t => t.GetProperty("turn").GetInt32() == turn)
                .GetProperty("seats").EnumerateArray().Single(r => r.GetProperty("empireIndex").GetInt32() == seat);

        static void Check(string mode, string alignment, int? delta, bool compared, bool passed, int drift = 0, int fog = 0)
        {
            var result = Report(mode);
            var row = Row(result);
            var frame = row.GetProperty("frameDelta");
            Assert(row.GetProperty("captureAlignment").GetString() == alignment &&
                row.GetProperty("yieldCompared").GetBoolean() == compared &&
                (delta.HasValue ? frame.GetInt32() == delta.Value : frame.ValueKind == JsonValueKind.Null),
                "Wrong observation identity, comparison eligibility or signed frame delta for " + mode);
            Assert(result.GetProperty("overallPassed").GetBoolean() == passed &&
                result.GetProperty("seatsInspected").GetInt32() == 1 &&
                result.GetProperty("yieldMismatchCount").GetInt32() == drift &&
                row.GetProperty("yieldMismatches").GetArrayLength() == drift &&
                result.GetProperty("fowViolationCount").GetInt32() == fog &&
                row.GetProperty("fowViolations").GetArrayLength() == fog,
                "Wrong comparison or independent fog result for " + mode);
            if (drift == 1)
            {
                var change = row.GetProperty("yieldMismatches")[0];
                Assert(change.GetProperty("metric").GetString() == "Fame" &&
                    change.GetProperty("godValue").GetDecimal() == 54m &&
                    change.GetProperty("seatValue").GetDecimal() == 30m &&
                    change.GetProperty("delta").GetDecimal() == -24m,
                    "The comparison borrowed the opening overview value or another seat.");
            }
        }

        run("ParityObservation294 matching observations", () => Check("exact", "ExactCapture", 0, true, true));
        run("ParityObservation294 exact capture detects a yield discrepancy", () =>
            Check("exact-difference", "ExactCapture", 0, true, false, drift: 1));
        run("ParityObservation294 exact capture still enforces fog", () =>
            Check("exact-fog", "ExactCapture", 0, true, false, fog: 1));
        run("ParityObservation294 one later tick in the same frame", () =>
            Check("tick", "LaterSameFrame", 0, false, false));
        foreach (string mode in new[] { "late", "late-equal", "late-fog", "full-late" })
            run("ParityObservation294 later frame " + mode, () =>
                Check(mode, "LaterSameTurn", -3, false, false, fog: mode == "late-fog" ? 1 : 0));
        run("ParityObservation294 forward frame with reversed time", () =>
            Check("reversed", "ClockConflict", -3, false, false));
        run("ParityObservation294 legacy frame without timestamps", () =>
            Check("legacy", "LegacyFrameOnly", 0, true, true));
        run("ParityObservation294 no spectator cannot certify parity", () =>
            Check("no-spectator", "NoSpectator", null, false, false));
        run("ParityObservation294 no spectator still enforces fog", () =>
            Check("no-spectator-fog", "NoSpectator", null, false, false, fog: 1));

        foreach (string mode in new[] { "different-load", "different-game", "different-turn", "different-count",
            "opening-load", "opening-frame", "opening-time", "seat-time", "seat-index", "missing-opening",
            "missing-opening-time", "missing-seat-time", "missing-spectator-time", "malformed-time",
            "null-time", "missing-frame" })
            run("ParityObservation294 no invented comparison for " + mode, () =>
            {
                var result = Report(mode);
                var row = result.GetProperty("turns").EnumerateArray().Single().GetProperty("seats").EnumerateArray().Single();
                string? state = row.GetProperty("captureAlignment").GetString();
                if (mode is "missing-seat-time" or "missing-spectator-time")
                    Assert(state == "UnverifiedClock", "A missing timestamp acquired a verified clock.");
                Assert(!string.IsNullOrWhiteSpace(state) && state is not
                    ("ExactCapture" or "LegacyFrameOnly" or "NoSpectator" or "LaterSameFrame" or "LaterSameTurn") &&
                    !row.GetProperty("yieldCompared").GetBoolean() && !result.GetProperty("overallPassed").GetBoolean() &&
                    result.GetProperty("yieldMismatchCount").GetInt32() == 0 &&
                    row.GetProperty("yieldMismatches").GetArrayLength() == 0,
                    "Incomplete or mismatched input yielded a comparable reading.");
            });

        foreach (string mode in new[] { "missing-seat-row", "no-seat-metrics" })
            run("ParityObservation294 no shared metrics " + mode, () =>
            {
                var result = Report(mode);
                Assert(!result.GetProperty("overallPassed").GetBoolean() &&
                    !Row(result).GetProperty("yieldCompared").GetBoolean() &&
                    Row(result).GetProperty("yieldMismatches").GetArrayLength() == 0,
                    "Matching timestamps alone certified an empty metric set.");
            });
        run("ParityObservation294 legacy drift retains its diagnostic", () =>
        {
            var result = Report("legacy-drift");
            Assert(!result.GetProperty("overallPassed").GetBoolean() &&
                result.GetProperty("frameMismatchCount").GetInt32() > 0 &&
                Row(result).GetProperty("frameDelta").GetInt32() == 3 &&
                result.GetProperty("yieldMismatchCount").GetInt32() == 1,
                "A clockless archive lost its legacy drift evidence.");
        });
        run("ParityObservation294 mixed archive retains independent coverage", () =>
        {
            var result = Report("mixed");
            Assert(result.GetProperty("overallPassed").GetBoolean() &&
                result.GetProperty("seatsInspected").GetInt32() == 2 &&
                result.GetProperty("turnsWithGodView").GetInt32() == 1 &&
                result.GetProperty("turnsWithoutGodView").GetInt32() == 1 &&
                Row(result).GetProperty("yieldCompared").GetBoolean() &&
                Row(result, 2).GetProperty("captureAlignment").GetString() == "NoSpectator" &&
                !Row(result, 2).GetProperty("yieldCompared").GetBoolean(),
                "A fog-only turn counted as a synchronized comparison or removed valid coverage.");
        });
        run("ParityObservation294 one seat cannot lend its clock to another", () =>
        {
            var result = Report("two-seats");
            Assert(Row(result).GetProperty("captureAlignment").GetString() == "ExactCapture" &&
                Row(result).GetProperty("yieldCompared").GetBoolean() &&
                !Row(result, seat: 1).GetProperty("yieldCompared").GetBoolean() &&
                result.GetProperty("yieldMismatchCount").GetInt32() == 0 &&
                !result.GetProperty("overallPassed").GetBoolean() &&
                Report("two-seats", seat: 0).GetProperty("overallPassed").GetBoolean() &&
                !Report("two-seats", seat: 1).GetProperty("overallPassed").GetBoolean(),
                "One valid seat masked another seat's clock conflict or the filter crossed seats.");
        });
        foreach (string mode in new[] { "empty", "no-seat", "filtered" })
            run("ParityObservation294 zero inspected seats " + mode, () =>
            {
                var result = mode == "filtered" ? Report("exact", seat: 1) : Report(mode);
                Assert(result.GetProperty("seatsInspected").GetInt32() == 0 &&
                    !result.GetProperty("overallPassed").GetBoolean(), "An empty selection passed parity.");
            });

        run("ParityObservation294 legacy partial roster retains frame-only support", () =>
            Check("legacy-partial", "LegacyFrameOnly", 0, true, true));
        foreach (string mode in new[] { "id-camel", "id-reordered", "id-tolerance" })
            run("ParityObservation294 valid capture " + mode, () => Check(mode, "ExactCapture", 0, true, true));

        foreach (string suffix in new[] { "missing-other", "missing-opening-other", "opening-duplicate", "duplicate",
            "outside", "outside-player", "missing-index", "null", "extra", "seat-fraction", "opening-fraction",
            "frame-fraction", "turn-fraction", "count-fraction", "index-fraction", "index-string", "padded",
            "seat-alias", "roster-alias", "opening-alias", "utc-alias", "meta-alias", "overview-alias",
            "clock-precision", "god-repeat", "player-repeat", "seat-dir", "turn-dir" })
            run("ParityObservation294 reject ambiguous identity " + suffix, () =>
            {
                var result = Report("id-" + suffix, limit: suffix == "turn-dir" ? 1 : null);
                var rows = result.GetProperty("turns").EnumerateArray()
                    .SelectMany(t => t.GetProperty("seats").EnumerateArray()).ToArray();
                Assert(rows.Length > 0 && rows.All(r => !r.GetProperty("yieldCompared").GetBoolean() &&
                    r.GetProperty("captureAlignment").GetString() is not ("ExactCapture" or "LegacyFrameOnly")) &&
                    !result.GetProperty("overallPassed").GetBoolean() &&
                    result.GetProperty("seatsCompared").GetInt32() == 0 &&
                    result.GetProperty("frameMismatchCount").GetInt32() > 0 &&
                    result.GetProperty("yieldMismatchCount").GetInt32() == 0,
                    "An ambiguous or incomplete identity gave parity credit for " + suffix);
                if (suffix == "seat-dir")
                    Assert(result.GetProperty("fowViolationCount").GetInt32() == 1,
                        "A repeated seat directory hid an independent visibility violation.");
            });
    }
}
