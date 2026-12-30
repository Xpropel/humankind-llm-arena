using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Exercise the dashboard through the same public report entry as the R294 fixtures.
    private static void RunParityWindow295Tests(Action<string, Action> run,
        Func<Action<string>, int?, JsonElement> read)
    {
        static DateTimeOffset Time(int tick) => DateTimeOffset.UnixEpoch.AddDays(1).AddTicks(tick);
        static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
        static GameOverviewDto Header(int frame, int tick, bool otherAlive = true) => new()
        {
            Turn = 1, IsInGame = true, GameId = "synthetic-game", LoadId = "synthetic-load",
            SandboxFrame = frame, CapturedAtUtc = Time(tick), PluginVersion = ArenaRelease.Current,
            WorldWidth = 2, WorldHeight = 1, WorldWrap = false, WorldSeed = 345678901,
            NumberOfMajorEmpires = 2,
            MajorEmpires =
            [
                new() { EmpireIndex = 0, IsAlive = true, FameExact = 30m },
                new() { EmpireIndex = 1, IsAlive = otherAlive, FameExact = 50m }
            ]
        };

        static EmpireCompleteHumanView Perspective(GameOverviewDto g, int seat, bool full) => new()
        {
            Meta = new()
            {
                EmpireIndex = seat, Turn = 1, GameId = g.GameId, LoadId = g.LoadId,
                WorldWidth = g.WorldWidth!.Value, WorldHeight = g.WorldHeight!.Value,
                WorldWrap = g.WorldWrap!.Value, NumberOfMajorEmpires = g.NumberOfMajorEmpires!.Value,
                IsAlive = g.MajorEmpires[seat].IsAlive, OwnFameExact = g.MajorEmpires[seat].FameExact,
                CapturedAtUtc = g.CapturedAtUtc, SandboxFrame = g.SandboxFrame!.Value,
                BridgeVersion = g.PluginVersion
            },
            Map = new() { HexTilesIncluded = full }
        };

        static SpectatorGodViewDto Observer(GameOverviewDto g, bool grid)
        {
            var sample = new SpectatorGodViewDto
            {
                Overview = g, HexTilesIncluded = grid,
                MajorEmpireViews = [Perspective(g, 1, grid), Perspective(g, 0, grid)]
            };
            if (grid)
                for (int i = 0; i < 2; i++)
                    sample.AllGodHexTiles.Add(new() { TileIndex = i, Column = i, Row = 0,
                        VisibilityState = "GodOmniscient", TerrainType = "TerrainType_Forest" });
            return sample;
        }

        static void WriteGzip(string file, byte[] bytes)
        {
            using var raw = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var zipped = new GZipStream(raw, CompressionLevel.Fastest);
            zipped.Write(bytes);
        }

        static JsonObject Stamp(GameOverviewDto g, byte[]? bytes = null)
        {
            var mark = new JsonObject { ["SandboxFrame"] = g.SandboxFrame!.Value, ["CapturedAtUtc"] = g.CapturedAtUtc };
            if (bytes != null) mark["Sha256"] = Hash(bytes);
            return mark;
        }

        static void Write(string folder, string mode)
        {
            const string summaryFile = "god_view_summary.json.gz";
            const string gridFile = "god_view_full_hexes.json.gz";
            var dir = Directory.CreateDirectory(Path.Combine(folder, "turns", "turn_0001"));
            string At(string file) => Path.Combine(dir.FullName, file);
            var basis = Header(96, 1);
            var player = Header(100, 10);
            var summary = Header(100, 10);
            var grid = Header(100, 10);
            switch (mode)
            {
                case "early": case "early-fog": case "no-window": case "summary-only":
                case "early-loss": case "grid-rewind": case "grid-utc-rewind":
                    summary = Header(97, 5);
                    grid = Header(99, 8);
                    break;
                case "early-tick": case "early-revival": summary = Header(100, 9); break;
                case "grid-only": grid = Header(99, 9); break;
                case "basis-ahead": basis = Header(100, 11); break;
                case "basis-frame": basis = Header(101, 1); break;
                case "basis-no-tick": basis = Header(96, 10); break;
                case "player-no-tick": grid = summary = Header(99, 10); break;
                case "player-before": grid = Header(100, 11); break;
                case "player-frame": grid = summary = Header(101, 8); break;
            }

            if (mode == "grid-rewind") grid = Header(96, 7);
            if (mode == "grid-utc-rewind") grid = Header(99, 4);
            if (mode == "early-loss") player.MajorEmpires[1].IsAlive = false;
            if (mode == "early-revival") summary.MajorEmpires[1].IsAlive = false;
            if (mode == "same-time-loss") grid.MajorEmpires[1].IsAlive = player.MajorEmpires[1].IsAlive = false;
            if (mode == "player-loss") player.MajorEmpires[1].IsAlive = false;
            if (mode == "other-load") summary.LoadId = "different-load";
            if (mode == "other-game") grid.GameId = "different-game";
            if (mode == "other-player") player.LoadId = "different-load";
            if (mode == "wrong-turn") grid.Turn = 2;
            if (mode == "not-running") grid.IsInGame = false;
            if (mode == "version") grid.PluginVersion = "different-version";
            if (mode == "width") summary.WorldWidth = 3;
            if (mode == "wrap") player.WorldWrap = true;
            if (mode == "seed") grid.WorldSeed = 37;
            if (mode == "unpublished-seed") summary.WorldSeed = grid.WorldSeed = player.WorldSeed = null;

            // A genuinely different earlier observation must not create a yield discrepancy.
            if (mode == "exact-difference" || summary.CapturedAtUtc != player.CapturedAtUtc)
                summary.MajorEmpires[0].FameExact = 90m;
            if (grid.CapturedAtUtc != player.CapturedAtUtc) grid.MajorEmpires[0].FameExact = 80m;
            var first = Observer(summary, false);
            var second = Observer(grid, true);
            var seat = Perspective(player, 0, true);
            switch (mode)
            {
                case "projections-incomplete": first.MajorEmpireViews.RemoveAt(0); break;
                case "duplicate-projection": second.MajorEmpireViews[1].Meta.EmpireIndex = 1; break;
                case "projection-time": first.MajorEmpireViews[0].Meta.CapturedAtUtc = Time(11); break;
                case "projection-load": second.MajorEmpireViews[0].Meta.LoadId = "different-load"; break;
                case "projection-life": second.MajorEmpireViews[0].Meta.IsAlive = false; break;
                case "projection-version": first.MajorEmpireViews[0].Meta.BridgeVersion = "other"; break;
                case "projection-old": first.MajorEmpireViews[0].Meta.BridgeVersion = ""; break;
                case "projection-seed": first.MajorEmpireViews[0].Meta.WorldSeed = 1; break;
                case "projection-hex": first.MajorEmpireViews[0].Map.HexTilesIncluded = true; break;
                case "grid-missing-tile": second.AllGodHexTiles.RemoveAt(0); break;
                case "grid-repeat": second.AllGodHexTiles[1] = second.AllGodHexTiles[0]; break;
                case "grid-unexplored": second.AllGodHexTiles[0].VisibilityState = "Unexplored"; break;
                case "grid-gap": second.DiagnosticsWarnings.Add("GodView.AllTerritories:synthetic"); break;
                case "missing-major": first.Overview.MajorEmpires.RemoveAt(1); break;
                case "duplicate-major": player.MajorEmpires[1].EmpireIndex = 0; break;
                case "wrong-role": second.HexTilesIncluded = false; break;
                case "wrong-seat": seat.Meta.EmpireIndex = 1; break;
                case "seat-time": seat.Meta.CapturedAtUtc = Time(9); break;
                case "seat-life": seat.Meta.IsAlive = false; break;
                case "seat-world": seat.Meta.WorldHeight = 2; break;
                case "seat-load": seat.Meta.LoadId = "different-load"; break;
                case "seat-version": seat.Meta.BridgeVersion = "other"; break;
                case "seat-seed": seat.Meta.WorldSeed = 1; break;
            }

            void SaveSeat(int index, EmpireCompleteHumanView view)
            {
                string path = Directory.CreateDirectory(At("empire_" + index)).FullName;
                WriteGzip(Path.Combine(path, "human_view.json.gz"), JsonSerializer.SerializeToUtf8Bytes(view, PlayerArchiveJson.Write));
            }
            seat.Map.ExploredHexTiles.Add(new() { TileIndex = 0, VisibilityState =
                mode is "early-fog" or "bad-fog" or "exact-fog" ? "ExploredFogged" : "LiveVisible" });
            seat.Military.VisibleForeignArmies.Add(new() { OwnerEmpireIndex = 1, TileIndex = 0 });
            SaveSeat(0, seat);
            if (mode == "two-seats")
            {
                var other = Perspective(player, 1, true);
                other.Meta.LoadId = "different-load";
                SaveSeat(1, other);
            }

            byte[] opening = JsonSerializer.SerializeToUtf8Bytes(player, new JsonSerializerOptions { WriteIndented = true });
            byte[] s = JsonSerializer.SerializeToUtf8Bytes(first, PlayerArchiveJson.Write);
            byte[] g = JsonSerializer.SerializeToUtf8Bytes(second, PlayerArchiveJson.Write);
            var window = new JsonObject
            {
                ["Schema"] = 1, ["Mode"] = "BeforePlayerOpening", ["Turn"] = 1, ["Basis"] = Stamp(basis),
                ["Summary"] = Stamp(summary, s), ["Grid"] = Stamp(grid, g), ["Player"] = Stamp(player, opening)
            };

            if (mode is "grid-only" or "grid-exact" or "no-spectator" or "stale-summary") window["Summary"] = null;
            if (mode is "summary-only" or "no-spectator" or "stale-grid") window["Grid"] = null;
            if (mode is "bad-fog" or "summary-bytes") s = [..s, 32];
            if (mode == "grid-bytes") g = [..g, 32];
            if (mode == "player-bytes") opening = [..opening, 32];
            if (mode != "missing-player") File.WriteAllBytes(At("overview_start.json"), opening);
            if (mode is not ("grid-only" or "grid-exact" or "no-spectator" or "missing-summary"))
                WriteGzip(At(summaryFile), s);
            if (mode is not ("summary-only" or "no-spectator" or "missing-grid"))
                WriteGzip(At(gridFile), g);
            switch (mode)
            {
                case "no-window": return;
                case "window-directory": Directory.CreateDirectory(At("observer_window.json")); return;
                case "window-case":
                    File.WriteAllText(At("OBSERVER_WINDOW.JSON"), window.ToJsonString(), new UTF8Encoding(false));
                    return;
                case "pending": window = new() { ["Schema"] = 1, ["Turn"] = 1, ["Mode"] = "Pending" }; break;
                case "schema": window["Schema"] = 2; break;
                case "mode": window["Mode"] = "After"; break;
                case "turn": window["Turn"] = 2; break;
                case "extra": window["Unknown"] = 2; break;
                case "alias": window["summary"] = null; break;
                case "missing-key": window.Remove("Grid"); break;
                case "extra-stamp": window["Grid"]!["Unknown"] = true; break;
                case "wrong-hash-key": window["Basis"]!["Sha256"] = Hash(opening); break;
                case "hash-case": window["Player"]!["Sha256"] = Hash(opening).ToLowerInvariant(); break;
                case "recompressed": window["Summary"]!["Sha256"] = Hash(File.ReadAllBytes(At(summaryFile))); break;
                case "swapped": window["Summary"]!["Sha256"] = Hash(g); break;
                case "bad-type": window["Player"]!["SandboxFrame"] = 100.4m; break;
                case "wrong-proof": window["Summary"]!["CapturedAtUtc"] = Time(9); break;
                case "other-proof": window["Player"]!["SandboxFrame"] = 101; break;
                case "no-utc": window["Basis"]!["CapturedAtUtc"] = "1970-01-02T00:00:00"; break;
                case "wrong-offset": window["Basis"]!["CapturedAtUtc"] = Time(1).ToOffset(TimeSpan.FromHours(1)); break;
            }
            string raw = window.ToJsonString();
            if (mode == "duplicate") raw = raw.Insert(1, "\"Schema\":1,");
            File.WriteAllText(At("observer_window.json"), raw, new UTF8Encoding(false));
        }

        JsonElement Report(string mode, int? filter = null)
        {
            var result = read(dir => Write(dir, mode), filter);
            string text = result.GetRawText();
            Assert(!text.Contains("synthetic-game", StringComparison.Ordinal) &&
                !text.Contains("synthetic-load", StringComparison.Ordinal) &&
                !text.Contains("different-load", StringComparison.Ordinal) &&
                !text.Contains("Sha256", StringComparison.OrdinalIgnoreCase) &&
                !text.Contains("CapturedAtUtc", StringComparison.OrdinalIgnoreCase),
                "A private identity, digest or raw time escaped the parity inspector.");
            return result;
        }

        void Check(string mode, string expected, int? delta, bool compare = false, int fog = 0, int drift = 0)
        {
            var result = Report(mode);
            var turn = result.GetProperty("turns").EnumerateArray().Single();
            var row = turn.GetProperty("seats").EnumerateArray().Single();
            var frame = row.GetProperty("frameDelta");
            bool passed = compare && drift == 0 && fog == 0;
            Assert(row.GetProperty("captureAlignment").GetString() == expected &&
                (delta.HasValue ? frame.GetInt32() == delta.Value : frame.ValueKind == JsonValueKind.Null) &&
                row.GetProperty("yieldCompared").GetBoolean() == compare &&
                result.GetProperty("seatsCompared").GetInt32() == (compare ? 1 : 0) &&
                row.GetProperty("passed").GetBoolean() == passed &&
                turn.GetProperty("passed").GetBoolean() == passed &&
                result.GetProperty("overallPassed").GetBoolean() == passed &&
                result.GetProperty("fowViolationCount").GetInt32() == fog &&
                result.GetProperty("yieldMismatchCount").GetInt32() == drift,
                "Wrong observer window or evidence scope for " + mode);
        }

        foreach (string mode in new[] { "exact", "grid-exact", "projection-old", "unpublished-seed" })
            run("ParityWindow295 synchronized " + mode, () => Check(mode, "ExactCapture", 0, true));
        run("ParityWindow295 exact difference", () => Check("exact-difference", "ExactCapture", 0, true, drift: 1));
        run("ParityWindow295 exact visibility", () => Check("exact-fog", "ExactCapture", 0, true, fog: 1));
        foreach (string mode in new[] { "early", "early-loss", "summary-only" })
            run("ParityWindow295 earlier frame " + mode, () => Check(mode, "EarlierSameTurn", 3));
        run("ParityWindow295 no substitution by a later grid", () => Check("early-tick", "EarlierSameFrame", 0));
        run("ParityWindow295 grid only", () => Check("grid-only", "EarlierSameTurn", 1));
        run("ParityWindow295 independent player visibility", () => Check("early-fog", "EarlierSameTurn", 3, fog: 1));
        run("ParityWindow295 no spectator", () => Check("no-spectator", "NoSpectator", null));
        run("ParityWindow295 no early inference without a window", () => Check("no-window", "ClockConflict", 3));
        run("ParityWindow295 stale seat time", () => Check("seat-time", "ClockConflict", 0));
        foreach (string mode in new[] { "wrong-seat", "seat-life", "seat-world", "seat-load", "seat-version", "seat-seed" })
            run("ParityWindow295 player " + mode, () => Check(mode, "IdentityMismatch", 0));

        foreach (string mode in new[] { "basis-ahead", "basis-frame", "basis-no-tick", "player-no-tick",
            "player-before", "player-frame", "grid-rewind", "grid-utc-rewind", "same-time-loss", "player-loss",
            "early-revival", "other-load", "other-game", "other-player", "wrong-turn", "not-running", "version",
            "width", "wrap", "seed", "projections-incomplete", "duplicate-projection", "projection-time",
            "projection-load", "projection-life", "projection-version", "projection-seed", "projection-hex",
            "grid-missing-tile", "grid-repeat", "grid-unexplored", "grid-gap", "missing-major", "duplicate-major", "wrong-role",
            "stale-summary", "stale-grid", "summary-bytes", "grid-bytes", "player-bytes", "bad-fog",
            "missing-player", "missing-summary", "missing-grid", "window-directory", "window-case", "pending", "schema", "mode", "turn",
            "extra", "duplicate", "alias", "missing-key", "extra-stamp", "wrong-hash-key",
            "hash-case", "recompressed", "swapped", "bad-type", "wrong-proof", "other-proof", "no-utc", "wrong-offset" })
            run("ParityWindow295 reject " + mode, () => Check(mode, "UnverifiedWindow", null, fog: mode == "bad-fog" ? 1 : 0));

        run("ParityWindow295 a second player must prove its own opening", () =>
        {
            var result = Report("two-seats");
            Assert(!result.GetProperty("overallPassed").GetBoolean() &&
                result.GetProperty("seatsCompared").GetInt32() == 1 &&
                Report("two-seats", 0).GetProperty("overallPassed").GetBoolean() &&
                !Report("two-seats", 1).GetProperty("overallPassed").GetBoolean(),
                "A valid player lent its clock to an unrelated perspective.");
        });
    }
}
