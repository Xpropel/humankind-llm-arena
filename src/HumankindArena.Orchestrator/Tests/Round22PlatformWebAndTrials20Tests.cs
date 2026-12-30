using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 22 Track 3 (Stage 1 Coverage/Exposure Precision, WebDashboard Research Platform,
/// Watch backward-scrub &amp; real-run series synthesis, PlayerTrial ergonomics &amp; Observer defense-in-depth)
/// offline regression tests.
/// </summary>
public static class Round22PlatformWebAndTrials20Tests
{
    private static string FindRepoRoot()
    {
        foreach (string start in new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(Round22PlatformWebAndTrials20Tests).Assembly.Location) ?? string.Empty,
            Directory.GetCurrentDirectory()
        })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "manuals")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static string ReadRepo(string relPath) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar)));

    private static string StripComments(string src)
    {
        string noBlock = Regex.Replace(src, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        return Regex.Replace(noBlock, @"//[^\r\n]*", string.Empty);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static Assembly LoadWebDashboardAssembly()
    {
        string repoRoot = FindRepoRoot();
        string releaseDll = Path.Combine(repoRoot, "src", "HumankindArena.WebDashboard", "bin", "Release", "net8.0", "HumankindArena.WebDashboard.dll");
        if (File.Exists(releaseDll))
            return Assembly.LoadFrom(releaseDll);
        string debugDll = Path.Combine(repoRoot, "src", "HumankindArena.WebDashboard", "bin", "Debug", "net8.0", "HumankindArena.WebDashboard.dll");
        if (File.Exists(debugDll))
            return Assembly.LoadFrom(debugDll);
        throw new FileNotFoundException("HumankindArena.WebDashboard.dll not built; run dotnet build first.");
    }

    private static void WriteGzipJson(string path, object payload)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[] utf8 = JsonSerializer.SerializeToUtf8Bytes(payload);
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using var gz = new GZipStream(fs, CompressionLevel.Fastest);
        gz.Write(utf8, 0, utf8.Length);
    }

    private static object BuildHumanViewPayload(string gameId, string loadId, int turn, int frame, int seat, int seatCount, double fame, double money, int cities, int armies, bool atWar)
    {
        var tiles = new[]
        {
            new { TileIndex = seat, Column = seat, Row = 0, VisibilityState = "LiveVisible", TerritoryIndex = seat, TerrainType = "Prairie", Elevation = 1, IsWater = false, HasRiver = false, DistrictName = "", ResourceDepositName = "" }
        };
        var settlements = Enumerable.Range(0, cities).Select(c => new
        {
            TileIndex = seat,
            Column = seat,
            Row = 0,
            Name = $"City_{seat}_{c}",
            IsCapital = c == 0,
            Status = "City",
            Population = 5
        }).ToArray();
        var ownArmies = Enumerable.Range(0, armies).Select(a => new
        {
            TileIndex = seat,
            Column = seat,
            Row = 0,
            OwnerEmpireIndex = seat,
            ArmyGuid = (ulong)(1000 + seat * 10 + a),
            UnitsTotalCount = 2,
            CombatStrengthExact = 25.0
        }).ToArray();
        var relations = Enumerable.Range(0, seatCount).Where(i => i != seat).Select(other => new
        {
            OtherEmpireIndex = other,
            IsAtWar = atWar,
            DiplomaticState = atWar ? "War" : "Peace"
        }).ToArray();

        return new
        {
            Meta = new
            {
                GameId = gameId,
                LoadId = loadId,
                CapturedAtUtc = $"2026-12-16T00:{turn:D2}:00Z",
                SandboxFrame = frame,
                Turn = turn,
                WorldWidth = seatCount,
                WorldHeight = 1,
                WorldWrap = false,
                NumberOfMajorEmpires = seatCount,
                EmpireIndex = seat,
                BridgeVersion = "0.6.20",
                WorldSeed = (int?)null,
                EmpireName = $"Empire_{seat}",
                OwnFameExact = fame,
                FameLeaderboardEnabled = true,
                OwnFameRank = seat,
                IsAlive = true,
                IsReady = false,
                KnownFameStandings = Enumerable.Range(0, seatCount).Select(i => new
                {
                    EmpireIndex = i,
                    EmpireName = $"Empire_{i}",
                    CurrentFactionName = $"Culture_{i}",
                    EraIndex = 2,
                    FameExact = 100.0 + i,
                    Rank = i,
                    IsAlive = true,
                    IsSelf = i == seat
                }).ToArray()
            },
            Map = new
            {
                HexTilesIncluded = true,
                ExploredHexTiles = tiles,
                ExploredTerritories = new[] { new { TerritoryIndex = seat, OwnerEmpireIndex = seat } }
            },
            EraAndCulture = new { CurrentEraIndex = 2, CurrentFactionName = $"Culture_T{turn}_E{seat}", EraStarsEarned = turn, EraStarsRequired = 7 },
            Economy = new
            {
                MoneyStockExact = money,
                MoneyNetExact = 12.5,
                InfluenceStockExact = 80.0,
                ResearchNetExact = 24.0,
                TotalCitiesPopulation = cities * 5,
                CityCounts = new { CityCount = cities, CapturedCityCount = 0, OccupiedCityCount = 0 },
                Resources = Array.Empty<object>()
            },
            Settlements = settlements,
            Military = new { OwnArmies = ownArmies, OwnSquadrons = Array.Empty<object>(), ActiveBattles = Array.Empty<object>(), ActiveSieges = Array.Empty<object>() },
            Diplomacy = new { NumberOfWars = atWar ? 1 : 0, MajorRelations = relations, Demands = Array.Empty<object>(), SurrenderPropositions = Array.Empty<object>() },
            Technology = new { CompletedCount = turn + seat, Queue = Array.Empty<object>() },
            UnavailableSections = Array.Empty<string>()
        };
    }

    public static void Register(Action<string, Action> run)
    {
        run("R22-1: WatchLive preserves archived turn activity on backward scrub and recovers after live-tail pruning", () =>
        {
            var asm = LoadWebDashboardAssembly();
            var libType = asm.GetType("HumankindArena.WebDashboard.WatchLibrary")!;
            var tempRoot = Path.Combine(Path.GetTempPath(), "hk_r22_watch_scrub_" + Guid.NewGuid().ToString("N")[..8]);
            string runsDir = Path.Combine(tempRoot, "runs");
            string replayDir1 = Path.Combine(tempRoot, "replays_a");
            string replayDir2 = Path.Combine(tempRoot, "replays_b");
            Directory.CreateDirectory(runsDir);
            Directory.CreateDirectory(replayDir1);
            Directory.CreateDirectory(replayDir2);

            try
            {
                // Verify multi-root ParseExtraRoots supports comma and semicolon separators cleanly
                var parseExtra = libType.GetMethod("ParseExtraRoots", BindingFlags.NonPublic | BindingFlags.Static)!;
                var parsedRoots = (string[])parseExtra.Invoke(null, new object?[] { $"{replayDir1} ; {replayDir2} , {replayDir1}" })!;
                Assert(parsedRoots.Length == 2, $"Expected 2 deduplicated replay roots, got {parsedRoots.Length}.");

                // Seed a turn-based archive in runsDir with turns 1, 5, 10 and tool_calls across all 3 turns
                string runDir = Path.Combine(runsDir, "20261216_alpha_match");
                Directory.CreateDirectory(runDir);
                File.WriteAllText(Path.Combine(runDir, "match_manifest.json"), JsonSerializer.Serialize(new
                {
                    RunId = "20261216_alpha_match",
                    GameId = "game-r22-scrub",
                    LoadId = "load-r22",
                    LastLoadId = "load-r22",
                    StartedAtUtc = "2026-12-16T01:00:00Z",
                    Status = "Completed",
                    NumberOfMajorEmpires = 2,
                    FirstRecordedTurn = 1,
                    LastRecordedTurn = 10,
                    TotalLlmCalls = 6,
                    RedactedConfig = new
                    {
                        RunName = "AlphaResearchMatch",
                        PlayerSeats = new[] { 0, 1 },
                        DefaultModelProfile = new { Model = "model-a" }
                    }
                }));

                foreach (int t in new[] { 1, 5, 10 })
                {
                    WriteGzipJson(Path.Combine(runDir, "turns", $"turn_{t:D4}", "empire_0", "human_view.json.gz"),
                        BuildHumanViewPayload("game-r22-scrub", "load-r22", t, t * 10, seat: 0, seatCount: 2, fame: 100 + t * 10, money: 50 + t, cities: 1, armies: 1, atWar: false));
                }

                // Seed second replay in replayDir2 without WatchTitle or RunName -> falls back to directory name
                string dirOnlyReplay = Path.Combine(replayDir2, "Siege356");
                Directory.CreateDirectory(dirOnlyReplay);
                File.WriteAllText(Path.Combine(dirOnlyReplay, "match_manifest.json"), JsonSerializer.Serialize(new
                {
                    GameId = "game-r22-dir",
                    LoadId = "load-dir",
                    StartedAtUtc = "2026-12-16T02:00:00Z",
                    Status = "Completed",
                    NumberOfMajorEmpires = 2,
                    FirstRecordedTurn = 1,
                    LastRecordedTurn = 1,
                    TotalLlmCalls = 0
                }));
                WriteGzipJson(Path.Combine(dirOnlyReplay, "turns", "turn_0001", "empire_0", "human_view.json.gz"),
                    BuildHumanViewPayload("game-r22-dir", "load-dir", 1, 10, seat: 0, seatCount: 2, fame: 50, money: 10, cities: 1, armies: 1, atWar: false));

                var toolLines = new[]
                {
                    JsonSerializer.Serialize(new { Turn = 1, EmpireIndex = 0, Round = 1, ToolName = "move_army", Succeeded = true, TimestampUtc = "2026-12-16T01:01:00Z" }),
                    JsonSerializer.Serialize(new { Turn = 5, EmpireIndex = 0, Round = 2, ToolName = "city_queue", Succeeded = true, TimestampUtc = "2026-12-16T01:05:00Z" }),
                    JsonSerializer.Serialize(new { Turn = 10, EmpireIndex = 0, Round = 1, ToolName = "advance_era", Succeeded = true, TimestampUtc = "2026-12-16T01:10:00Z" })
                };
                File.WriteAllText(Path.Combine(runDir, "tool_calls.jsonl"), string.Join("\n", toolLines) + "\n");

                using var lib = (IDisposable)Activator.CreateInstance(
                    libType,
                    BindingFlags.NonPublic | BindingFlags.Instance,
                    null,
                    new object[] { runsDir, $"{replayDir1};{replayDir2}", "http://127.0.0.1:18765" },
                    null)!;

                var listMethod = libType.GetMethod("List", BindingFlags.NonPublic | BindingFlags.Instance)!;
                var archives = (Array)listMethod.Invoke(lib, new object[] { true })!;
                Assert(archives.Length == 2, $"Expected 2 archives across runs + multi-replays, got {archives.Length}.");

                // Verify display title derivation: RedactedConfig.RunName -> directory name (NO hardcoded demo title for Siege356!)
                object? alphaArchive = null;
                object? dirArchive = null;
                foreach (var a in archives)
                {
                    var matchProp = a!.GetType().GetProperty("Match")!.GetValue(a)!;
                    string title = (string)matchProp.GetType().GetProperty("Title")!.GetValue(matchProp)!;
                    if (title == "AlphaResearchMatch") alphaArchive = a;
                    if (title == "Siege356") dirArchive = a;
                }
                Assert(alphaArchive != null, "Archive without WatchTitle must derive title from RedactedConfig.RunName.");
                Assert(dirArchive != null, "Archive named 'Siege356' without WatchTitle/RunName must use directory name 'Siege356', not hardcoded demo label.");

                // Scrub forward to Turn 10 first, THEN scrub BACKWARD to Turn 5 and Turn 1 -> Activity must NEVER be evicted!
                var archiveAsync = libType.GetMethod("ArchiveAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
                string[] ReadActivityNames(string pointKey)
                {
                    var task = (Task)archiveAsync.Invoke(lib, new object[] { alphaArchive!, pointKey, 0, CancellationToken.None })!;
                    task.GetAwaiter().GetResult();
                    object? frame = task.GetType().GetProperty("Result")!.GetValue(task);
                    Assert(frame != null, $"ArchiveAsync returned null for {pointKey}.");
                    var actList = (IEnumerable)frame!.GetType().GetProperty("Activity")!.GetValue(frame)!;
                    return actList.Cast<object>().Select(x => (string)x.GetType().GetProperty("Name")!.GetValue(x)!).ToArray();
                }

                var t10Acts = ReadActivityNames("turn_0010");
                var t5Acts = ReadActivityNames("turn_0005");
                var t1Acts = ReadActivityNames("turn_0001");
                Assert(t10Acts.Contains("advance_era"), "Turn 10 must contain advance_era.");
                Assert(t5Acts.Contains("city_queue"), "Backward scrub to Turn 5 must preserve city_queue.");
                Assert(t1Acts.Contains("move_army"), "Backward scrub to Turn 1 must preserve move_army.");

                // Now simulate live-tail pruning on Turn 10 (liveTail: true) followed by archive read of Turn 1:
                // cache must detect PrunedBeforeTurn > 1 and cleanly reload Turn 1 activity!
                var appendMethod = libType.GetMethod("AppendActivity", BindingFlags.NonPublic | BindingFlags.Instance)!;
                var task10 = (Task)archiveAsync.Invoke(lib, new object[] { alphaArchive!, "turn_0010", 0, CancellationToken.None })!;
                task10.GetAwaiter().GetResult();
                var sample10 = task10.GetType().GetProperty("Result")!.GetValue(task10)!;
                ((Task)appendMethod.Invoke(lib, new object?[] { runDir, sample10, 0, CancellationToken.None, null, true })!).GetAwaiter().GetResult();

                // Clear WatchFrame cache so ArchiveAsync invokes AppendActivity for turn_0001 again
                var cacheField = libType.GetField("cache", BindingFlags.NonPublic | BindingFlags.Instance)!;
                ((IDictionary)cacheField.GetValue(lib)!).Clear();
                var t1Recovered = ReadActivityNames("turn_0001");
                Assert(t1Recovered.Contains("move_army"), "Turn 1 activity must recover cleanly even after live-tail pruning on Turn 10.");
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        });

        run("R22-2: WatchSeries synthesizes /api/watch/series from turns/turn_*/ for real LLM matches with strict seat isolation", () =>
        {
            var asm = LoadWebDashboardAssembly();
            var libType = asm.GetType("HumankindArena.WebDashboard.WatchLibrary")!;
            var tempRoot = Path.Combine(Path.GetTempPath(), "hk_r22_watch_series_" + Guid.NewGuid().ToString("N")[..8]);
            string runsDir = Path.Combine(tempRoot, "runs");
            Directory.CreateDirectory(runsDir);

            try
            {
                foreach (string state in new[] { "Completed", "Running", "Paused" })
                {
                    string runDir = Path.Combine(runsDir, $"run_{state}");
                    Directory.CreateDirectory(runDir);
                    string gameId = $"game-{state}";
                    File.WriteAllText(Path.Combine(runDir, "match_manifest.json"), JsonSerializer.Serialize(new
                    {
                        RunId = $"run_{state}",
                        GameId = gameId,
                        LoadId = $"load-{state}",
                        LastLoadId = $"load-{state}",
                        StartedAtUtc = "2026-12-16T03:00:00Z",
                        Status = state,
                        NumberOfMajorEmpires = 2,
                        FirstRecordedTurn = 1,
                        LastRecordedTurn = 3,
                        TotalLlmCalls = 12,
                        WatchTitle = $"Series-{state}"
                    }));

                    for (int t = 1; t <= 3; t++)
                    {
                        WriteGzipJson(Path.Combine(runDir, "turns", $"turn_{t:D4}", "empire_0", "human_view.json.gz"),
                            BuildHumanViewPayload(gameId, $"load-{state}", t, t * 20, seat: 0, seatCount: 2, fame: 100 * t, money: 50 * t, cities: t, armies: 2, atWar: t >= 2));
                        // Seat 1 only written on turns 1..2 to verify seat 0 isolation never requires seat 1
                        if (t <= 2)
                        {
                            WriteGzipJson(Path.Combine(runDir, "turns", $"turn_{t:D4}", "empire_1", "human_view.json.gz"),
                                BuildHumanViewPayload(gameId, $"load-{state}", t, t * 20, seat: 1, seatCount: 2, fame: 200 * t, money: 80 * t, cities: 1, armies: 3, atWar: t >= 2));
                        }
                    }
                }

                using var lib = (IDisposable)Activator.CreateInstance(
                    libType,
                    BindingFlags.NonPublic | BindingFlags.Instance,
                    null,
                    new object[] { runsDir, Array.Empty<string>(), "http://127.0.0.1:18765" },
                    null)!;

                var listMethod = libType.GetMethod("List", BindingFlags.NonPublic | BindingFlags.Instance)!;
                var seriesMethod = libType.GetMethod("Series", BindingFlags.NonPublic | BindingFlags.Instance)!;
                var archives = (Array)listMethod.Invoke(lib, new object[] { true })!;
                Assert(archives.Length == 3, $"Expected 3 real LLM matches, got {archives.Length}.");

                foreach (var archive in archives)
                {
                    // Player scope viewer=0 must ONLY return Seat 0 with all 3 turns
                    var seat0Lines = (Array?)seriesMethod.Invoke(lib, new object[] { archive!, 0 });
                    Assert(seat0Lines != null && seat0Lines.Length == 1, "Player viewer=0 must receive exactly 1 WatchLine.");
                    var line0 = seat0Lines!.GetValue(0)!;
                    Assert((int)line0.GetType().GetProperty("Seat")!.GetValue(line0)! == 0, "Player viewer=0 line must belong to seat 0.");
                    var pts0 = ((IEnumerable)line0.GetType().GetProperty("Points")!.GetValue(line0)!).Cast<object>().ToArray();
                    Assert(pts0.Length == 3, $"Expected 3 synthesized turns for seat 0, got {pts0.Length}.");
                    var pt3 = pts0[2];
                    Assert((int)pt3.GetType().GetProperty("Turn")!.GetValue(pt3)! == 3 &&
                           (double?)pt3.GetType().GetProperty("Fame")!.GetValue(pt3) == 300.0 &&
                           (double?)pt3.GetType().GetProperty("Wars")!.GetValue(pt3) == 1.0 &&
                           (int?)pt3.GetType().GetProperty("WarCounter")!.GetValue(pt3) == 1,
                        "Synthesized Turn 3 WatchMeasure values must match human_view.json.gz.");

                    // God scope viewer=-1 must return both seats (seat 0: 3 pts, seat 1: 2 pts)
                    var godLines = (Array?)seriesMethod.Invoke(lib, new object[] { archive!, -1 });
                    Assert(godLines != null && godLines.Length == 2, "God viewer=-1 must synthesize both seats.");
                }
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        });

        run("R22-3: WebDashboard /api/runs pagination + overrides, /api/compare provenance & streaming CSV export safety/escaping", () =>
        {
            var asm = LoadWebDashboardAssembly();
            var svcType = asm.GetType("HumankindArena.WebDashboard.LiveTelemetryService")!;
            var tempRoot = Path.Combine(Path.GetTempPath(), "hk_r22_platform_web_" + Guid.NewGuid().ToString("N")[..8]);
            string runsDir = Path.Combine(tempRoot, "runs");
            Directory.CreateDirectory(runsDir);

            try
            {
                void SeedRun(string id, string bridgeMvid, string seat1Model, long promptTok, int attempts, string factionLabel)
                {
                    string d = Path.Combine(runsDir, id);
                    Directory.CreateDirectory(d);
                    File.WriteAllText(Path.Combine(d, "match_manifest.json"), JsonSerializer.Serialize(new
                    {
                        RunId = id,
                        Status = "Completed",
                        StartedAtUtc = "2026-12-16T04:00:00Z",
                        EndedAtUtc = "2026-12-16T04:10:00Z",
                        CompletionReason = "MaxTurnsReached",
                        NumberOfMajorEmpires = 2,
                        FirstRecordedTurn = 1,
                        LastRecordedTurn = 2,
                        TotalTurnsCompleted = 2,
                        TotalLlmCalls = 2,
                        PluginVersion = "0.6.20",
                        SystemPromptSha256 = new string('A', 64),
                        ToolCatalogSha256 = new string('B', 64),
                        Build = new
                        {
                            Contracts = new string('1', 32),
                            Host = new string('2', 32),
                            Client = new string('3', 32),
                            ManualsSha256 = new string('4', 64),
                            Game = new { Bridge = bridgeMvid, Contracts = new string('1', 32), Simulation = new string('5', 32) }
                        },
                        RedactedConfig = new
                        {
                            RunName = $"Exp_{id}",
                            MaxTurns = 10,
                            PlayerSeats = new[] { 0, 1 },
                            DefaultModelProfile = new { Model = "deepseek-v4.1-flash-1017", ProviderName = "XS", ReasoningEffort = "max", ApiKey = "sk-live-" + new string('0', 20) },
                            EmpireModelOverrides = new Dictionary<string, object>
                            {
                                ["0"] = new { Model = "deepseek-v4.1-flash-1017", ProviderName = "XS", ReasoningEffort = "max", ApiKey = "sk-live-" + new string('1', 20) },
                                ["1"] = new { Model = seat1Model, ProviderName = "OpenAI", ReasoningEffort = "high", ApiKey = "sk-live-" + new string('2', 20) }
                            }
                        }
                    }));
                    File.WriteAllText(Path.Combine(d, "turn_metrics.jsonl"),
                        JsonSerializer.Serialize(new
                        {
                            Turn = 1,
                            TimestampUtc = "2026-12-16T04:01:00Z",
                            TurnElapsedMs = 15000.0,
                            TurnPromptTokens = promptTok,
                            TurnCompletionTokens = 200L,
                            TurnReasoningTokens = 80L,
                            Empires = new[]
                            {
                                new { EmpireIndex = 0, EmpireName = "Alpha, \"The Great\"", CurrentFactionLocalizedName = factionLabel, EraIndex = 2, EraStarsCount = 3, Fame = 420.5, CityCount = 2, TerritoryCount = 4, ArmyCount = 3, CombatStrength = 88.5, MoneyStock = 300.0, MoneyNet = 25.0, InfluenceStock = 120.0, InfluenceNet = 10.0, ResearchNet = 40.0, Stability = 85.0, ExploredTileCount = 120 }
                            }
                        }) + "\n");
                    File.WriteAllText(Path.Combine(d, "llm_calls.jsonl"),
                        JsonSerializer.Serialize(new
                        {
                            CallSequence = 1,
                            TimestampUtc = "2026-12-16T04:01:05Z",
                            Turn = 1,
                            SubPhaseIndex = 1,
                            Round = 1,
                            CallIndexWithinTurn = 1,
                            PhaseKind = "Interactive",
                            EmpireIndex = 1,
                            FactionName = factionLabel,
                            EraIndex = 2,
                            RequestedModel = seat1Model,
                            ServedModel = seat1Model,
                            ReasoningEffort = "high",
                            MaxOutputTokens = 131072,
                            Succeeded = true,
                            HttpStatusCode = 200,
                            Attempts = attempts,
                            PriorHttpStatuses = attempts > 1 ? new[] { 429 } : Array.Empty<int>(),
                            FinishReason = "tool_calls",
                            ParseSucceeded = true,
                            UsageReported = true,
                            PromptTokens = promptTok,
                            CachedTokens = promptTok / 2,
                            CompletionTokens = 200,
                            ReasoningTokens = 80,
                            TotalTokens = promptTok + 200,
                            TotalElapsedMs = 4200.0,
                            ActiveToolCount = 12,
                            CommandCount = 1,
                            GuardLevel = 0,
                            PromptChars = 8000,
                            ContinuationChars = 0,
                            ErrorMessage = "sk-live-" + new string('3', 20)
                        }) + "\n");
                    File.WriteAllText(Path.Combine(d, "tool_calls.jsonl"),
                        string.Join("\n", new[]
                        {
                            JsonSerializer.Serialize(new { TimestampUtc = "2026-12-16T04:01:06Z", Turn = 1, Round = 1, EmpireIndex = 1, ToolName = "city_queue", Succeeded = true, ErrorCode = "", IsEndTurnGate = false, PendingVerification = false, DurationMs = 35.5, OrderRows = 1, ProviderCallSequence = 1, ArgumentsJson = "{\"secret\":\"PRIVATE_DIARY_SECRET\"}" }),
                            JsonSerializer.Serialize(new { TimestampUtc = "2026-12-16T04:01:07Z", Turn = 1, Round = 2, EmpireIndex = 1, ToolName = "end_turn", Succeeded = false, ErrorCode = "UnresolvedBlocker", IsEndTurnGate = true, PendingVerification = false, DurationMs = 12.0, OrderRows = 0, ProviderCallSequence = 1, ArgumentsJson = "{\"summary\":\"PRIVATE_SUMMARY\"}" })
                        }) + "\n");
                    File.WriteAllText(Path.Combine(d, "action_audit.jsonl"),
                        JsonSerializer.Serialize(new { Turn = 1, EmpireIndex = 1, Round = 1, ActionType = "city_queue", Outcome = "Applied", IsTimeout = false }) + "\n");
                }

                SeedRun("run_A", new string('a', 32), "gpt-5.4-arena", promptTok: 1000, attempts: 2, factionLabel: "Babylon, \"Era1\"");
                SeedRun("run_B", new string('a', 32), "qwen4-max", promptTok: 2000, attempts: 1, factionLabel: "Egypt");
                SeedRun("run_C", new string('b', 32), "claude-4.5", promptTok: 1500, attempts: 1, factionLabel: "Hittites");

                var svc = Activator.CreateInstance(svcType, new object[] { runsDir, "http://127.0.0.1:18765" })!;

                // 1) /api/runs pagination + EmpireModelOverrides summary + zero secrets
                var listRuns = svcType.GetMethod("ListRuns", new[] { typeof(int?) })!;
                var top2 = (List<object>)listRuns.Invoke(svc, new object?[] { 2 })!;
                Assert(top2.Count == 2, $"ListRuns(limit: 2) must return 2 runs, got {top2.Count}.");
                string top2Json = JsonSerializer.Serialize(top2);
                Assert(top2Json.Contains("\"empireModelOverrides\"", StringComparison.Ordinal) &&
                       top2Json.Contains("\"seatModels\"", StringComparison.Ordinal) &&
                       top2Json.Contains("\"runId\"", StringComparison.Ordinal) &&
                       !top2Json.Contains("sk-live-", StringComparison.Ordinal),
                    $"ListRuns must include per-seat EmpireModelOverrides without leaking secrets:\n{top2Json}");

                // 2) /api/compare?runs=run_A,run_B (same build) & run_A,run_C (different build) + traversal rejection
                var compareMethod = svcType.GetMethod("TryBuildRunsComparison")!;
                object?[] cmpArgs = { "run_A,run_B", null, null, 0 };
                bool okCmp = (bool)compareMethod.Invoke(svc, cmpArgs)!;
                Assert(okCmp && (int)cmpArgs[3]! == 200, "TryBuildRunsComparison(run_A,run_B) must succeed with 200.");
                string cmpJson = JsonSerializer.Serialize(cmpArgs[1]);
                using (var doc = JsonDocument.Parse(cmpJson))
                {
                    var rootEl = doc.RootElement;
                    Assert(rootEl.GetProperty("runCount").GetInt32() == 2 &&
                           rootEl.GetProperty("sameBuild").GetBoolean(),
                        "Same-build comparison must report runCount=2 and sameBuild=true.");
                    var runAEl = rootEl.GetProperty("runs")[0];
                    Assert(runAEl.GetProperty("turnCount").GetInt32() == 1 &&
                           runAEl.GetProperty("tokens").GetProperty("promptTokens").GetInt64() == 1000 &&
                           runAEl.GetProperty("tokens").GetProperty("cachedTokens").GetInt64() == 500 &&
                           runAEl.GetProperty("tokens").GetProperty("reasoningTokens").GetInt64() == 80 &&
                           runAEl.GetProperty("tokens").GetProperty("retries").GetInt64() == 1 &&
                           runAEl.GetProperty("orders").GetProperty("toolCalls").GetInt64() == 2 &&
                           runAEl.GetProperty("orders").GetProperty("gateRejections").GetInt64() == 1 &&
                           runAEl.GetProperty("orders").GetProperty("actionAudit").GetProperty("applied").GetInt64() == 1 &&
                           runAEl.GetProperty("errors").GetProperty("errorBreakdown").GetProperty("UnresolvedBlocker").GetInt32() == 1 &&
                           runAEl.GetProperty("errors").GetProperty("httpErrorStatusBreakdown").GetProperty("429").GetInt32() == 1 &&
                           runAEl.GetProperty("buildProvenance").GetProperty("build").GetProperty("game").GetProperty("bridge").GetString() == new string('a', 32) &&
                           runAEl.GetProperty("seatModels").GetProperty("1").GetString() == "gpt-5.4-arena",
                        $"Comparison payload missing expected telemetry/provenance fields:\n{cmpJson}");
                }
                Assert(!cmpJson.Contains("sk-live-", StringComparison.Ordinal) &&
                       !cmpJson.Contains("PRIVATE_DIARY_SECRET", StringComparison.Ordinal),
                    "Comparison payload must never leak secrets or raw arguments.");

                object?[] diffBuildArgs = { "run_A,run_C", null, null, 0 };
                Assert((bool)compareMethod.Invoke(svc, diffBuildArgs)!, "TryBuildRunsComparison(run_A,run_C) must succeed.");
                using (var diffDoc = JsonDocument.Parse(JsonSerializer.Serialize(diffBuildArgs[1])))
                    Assert(!diffDoc.RootElement.GetProperty("sameBuild").GetBoolean(), "Cross-build compare must report sameBuild=false.");

                foreach (string badRuns in new[] { "", "../run_A", "run_A,../run_B", "run_A\\sub", ".." })
                {
                    object?[] badArgs = { badRuns, null, null, 0 };
                    bool okBad = (bool)compareMethod.Invoke(svc, badArgs)!;
                    Assert(!okBad && (int)badArgs[3]! == 400, $"Unsafe compare query '{badRuns}' must fail with 400.");
                }
                object?[] missingArgs = { "nonexistent_run", null, null, 0 };
                Assert(!(bool)compareMethod.Invoke(svc, missingArgs)! && (int)missingArgs[3]! == 404,
                    "Unknown run ID must fail with 404.");

                // 3) Streaming CSV exports + RFC 4180 escaping + traversal safety + zero secrets
                var csvEscape = svcType.GetMethod("CsvEscape", BindingFlags.NonPublic | BindingFlags.Static)!;
                Assert((string)csvEscape.Invoke(null, new object?[] { "Alpha, \"The Great\"\nLine2" })! == "\"Alpha, \"\"The Great\"\" Line2\"",
                    "CsvEscape must quote commas/quotes and flatten embedded newlines cleanly.");

                var resolveExport = svcType.GetMethod("TryResolveExportRun")!;
                foreach (string badRun in new[] { "", ".", "..", "../runs", "run_A/turns", "run_A\\turns", "C:run_A" })
                {
                    object?[] resArgs = { badRun, "turn_metrics.jsonl", null, null, null, 0 };
                    bool okRes = (bool)resolveExport.Invoke(svc, resArgs)!;
                    Assert(!okRes && (int)resArgs[5]! == 400, $"Path-traversal run '{badRun}' must be rejected with 400.");
                }
                object?[] notFoundExp = { "missing_run_xyz", "turn_metrics.jsonl", null, null, null, 0 };
                Assert(!(bool)resolveExport.Invoke(svc, notFoundExp)! && (int)notFoundExp[5]! == 404,
                    "Unknown export run must return 404.");

                string RunCsvStream(string methodName, string jsonlName)
                {
                    object?[] rArgs = { "run_A", jsonlName, null, null, null, 0 };
                    Assert((bool)resolveExport.Invoke(svc, rArgs)!, $"TryResolveExportRun failed for {jsonlName}.");
                    using var ms = new MemoryStream();
                    var streamMethod = svcType.GetMethod(methodName)!;
                    ((Task)streamMethod.Invoke(svc, new object?[] { rArgs[2], rArgs[3], ms, CancellationToken.None })!).GetAwaiter().GetResult();
                    return Encoding.UTF8.GetString(ms.ToArray());
                }

                string turnsCsv = RunCsvStream("StreamTurnsCsvAsync", "turn_metrics.jsonl");
                string llmCsv = RunCsvStream("StreamLlmCallsCsvAsync", "llm_calls.jsonl");
                string toolCsv = RunCsvStream("StreamToolCallsCsvAsync", "tool_calls.jsonl");

                Assert(turnsCsv.StartsWith("run_id,turn,timestamp_utc,", StringComparison.Ordinal) &&
                       turnsCsv.Contains("\"Alpha, \"\"The Great\"\"\"", StringComparison.Ordinal) &&
                       turnsCsv.Contains("\"Babylon, \"\"Era1\"\"\"", StringComparison.Ordinal),
                    $"turns.csv header or RFC 4180 escaping invalid:\n{turnsCsv}");
                Assert(llmCsv.StartsWith("run_id,call_sequence,timestamp_utc,", StringComparison.Ordinal) &&
                       llmCsv.Contains("gpt-5.4-arena", StringComparison.Ordinal) &&
                       !llmCsv.Contains("sk-live-", StringComparison.Ordinal),
                    $"llm-calls.csv invalid or leaked secret:\n{llmCsv}");
                Assert(toolCsv.StartsWith("run_id,seq,timestamp_utc,", StringComparison.Ordinal) &&
                       toolCsv.Contains("city_queue", StringComparison.Ordinal) &&
                       toolCsv.Contains("UnresolvedBlocker", StringComparison.Ordinal) &&
                       !toolCsv.Contains("PRIVATE_DIARY_SECRET", StringComparison.Ordinal) &&
                       !toolCsv.Contains("PRIVATE_SUMMARY", StringComparison.Ordinal),
                    $"tool-calls.csv invalid or leaked private arguments:\n{toolCsv}");
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        });

        run("R22-4: PlayerTrial honors RequireServedModelMatch=false, parallelToolCalls downgrade in WireMatch, and RequiredTargetPairs", () =>
        {
            // 1) RequireServedModelMatch=false vs true
            var strictProfile = new LlmEndpointProfile
            {
                BaseUrl = "https://example.invalid/v1",
                Model = "requested-alias",
                Stream = false,
                ReasoningEffort = "high",
                MaxOutputTokens = 32768,
                ParallelToolCalls = true,
                RequireServedModelMatch = true
            };
            var mismatchedRes = new LlmStreamCallResult
            {
                StreamRequested = false,
                SseChunkCount = 0,
                RequestedModel = "requested-alias",
                ServedModel = "served-snapshot-202612",
                MaxOutputTokens = 32768,
                ReasoningEffort = "high"
            };
            Assert(!PlayerTrial.ServedModelAccepted(strictProfile, mismatchedRes),
                "RequireServedModelMatch=true must reject mismatched ServedModel.");
            strictProfile.RequireServedModelMatch = false;
            Assert(PlayerTrial.ServedModelAccepted(strictProfile, mismatchedRes),
                "RequireServedModelMatch=false must accept mismatched ServedModel.");

            // 2) WireMatch accepts exact parallel=true AND downgraded parallel=false when profile.ParallelToolCalls=true,
            //    but NEVER accepts parallel=true when profile.ParallelToolCalls=false!
            var msgs = new List<LlmChatMessage> { new() { Role = "system", Content = "frozen" } };
            object[] tools = { new { type = "function", function = new { name = "view_panel" } } };
            string payloadParallelTrue = OpenAiStreamingClient.BuildChatCompletionsPayloadJson(strictProfile, msgs, false, tools, "auto", true);
            string payloadParallelFalse = OpenAiStreamingClient.BuildChatCompletionsPayloadJson(strictProfile, msgs, false, tools, "auto", false);

            mismatchedRes.RequestPayloadJson = payloadParallelTrue;
            Assert(PlayerTrial.WireMatch(strictProfile, msgs, tools, mismatchedRes),
                "WireMatch must accept parallel=true when profile.ParallelToolCalls=true.");
            mismatchedRes.RequestPayloadJson = payloadParallelFalse;
            Assert(PlayerTrial.WireMatch(strictProfile, msgs, tools, mismatchedRes),
                "WireMatch must accept downgraded parallel=false when profile.ParallelToolCalls=true.");

            strictProfile.ParallelToolCalls = false;
            mismatchedRes.RequestPayloadJson = payloadParallelFalse;
            Assert(PlayerTrial.WireMatch(strictProfile, msgs, tools, mismatchedRes),
                "WireMatch must accept parallel=false when profile.ParallelToolCalls=false.");
            mismatchedRes.RequestPayloadJson = payloadParallelTrue;
            Assert(!PlayerTrial.WireMatch(strictProfile, msgs, tools, mismatchedRes),
                "WireMatch must reject unexpected parallel=true when profile.ParallelToolCalls=false.");

            // 3) RequiredTargetPairs (multi-target same tab + colon targets) alongside backward-compatible RequiredTargets
            var multiTrial = new PlayerTrial.Trial
            {
                RequiredPanels = new[] { "economy", "diplomacy" },
                RequiredTargetPairs = new[] { "diplomacy:0", "diplomacy:1", "wonders:project_cost:A:42" }
            };
            var seen = new HashSet<string>(StringComparer.Ordinal);
            Assert(PlayerTrial.MissingRequirements(multiTrial, seen).SequenceEqual(new[] { "economy", "diplomacy:0", "diplomacy:1", "wonders:project_cost:A:42" }),
                "Initial MissingRequirements should list uncovered panels and all RequiredTargetPairs.");
            Assert(!PlayerTrial.ReadPanel(multiTrial, "diplomacy", "2", true, seen),
                "Unrequested target diplomacy:2 must not satisfy diplomacy pairs.");
            Assert(!PlayerTrial.ReadPanel(multiTrial, "wonders", "project_cost:a:42", true, seen),
                "RequiredTargetPairs target comparison must stay case-sensitive.");
            Assert(PlayerTrial.ReadPanel(multiTrial, "diplomacy", "0", true, seen),
                "diplomacy:0 must be accepted.");
            Assert(PlayerTrial.MissingRequirements(multiTrial, seen).SequenceEqual(new[] { "economy", "diplomacy:1", "wonders:project_cost:A:42" }),
                "After diplomacy:0, diplomacy:1 must remain missing.");
            Assert(PlayerTrial.ReadPanel(multiTrial, "diplomacy", "1", true, seen) &&
                   PlayerTrial.ReadPanel(multiTrial, "economy", null, true, seen) &&
                   PlayerTrial.ReadPanel(multiTrial, "wonders", "project_cost:A:42", true, seen),
                "Remaining required pairs and panels must satisfy cleanly.");
            Assert(PlayerTrial.MissingRequirements(multiTrial, seen).Length == 0,
                "All RequiredTargetPairs and RequiredPanels should now be satisfied.");

            // Invalid target pair syntax rejected
            Assert(!PlayerTrial.TryParseTargetPair("diplomacy", out _, out _) &&
                   !PlayerTrial.TryParseTargetPair(":0", out _, out _) &&
                   !PlayerTrial.TryParseTargetPair("diplomacy:", out _, out _) &&
                   !PlayerTrial.TryParseTargetPair("Diplomacy:0", out _, out _),
                "Malformed RequiredTargetPairs entries must be rejected.");
        });

        run("R22-5: Hygiene — Track 3 line caps (<=980), zero personal demo hardcoding, Observer HasAppeared & un-restricted CulturalOsmosisDto.Details", () =>
        {
            string[] track3CsFiles =
            {
                "src/HumankindArena.WebDashboard/Program.cs",
                "src/HumankindArena.WebDashboard/Watch/WatchLive.cs",
                "src/HumankindArena.WebDashboard/Watch/WatchLibrary.cs",
                "src/HumankindArena.WebDashboard/Watch/WatchSeries.cs",
                "src/HumankindArena.WebDashboard/Telemetry/LiveTelemetryService.cs",
                "src/HumankindArena.WebDashboard/Telemetry/LiveTelemetryService.ResearchExport.cs",
                "src/HumankindArena.Orchestrator/Scenarios/PlayerTrial.cs",
                "src/HumankindArena.Orchestrator/Tests/Round22PlatformWebAndTrials20Tests.cs"
            };
            string repoRoot = FindRepoRoot();
            foreach (string rel in track3CsFiles)
            {
                string full = Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Expected Track 3 file missing: {rel}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines <= 980, $"File '{rel}' exceeds 980-line cap ({lines} lines).");
            }

            string watchLib = StripComments(ReadRepo("src/HumankindArena.WebDashboard/Watch/WatchLibrary.cs"));
            foreach (string forbidden in new[] { "Siege356", "_runTwinY", "_runControlV", "_runReserveV", "_runCrisisU", "_runWorldP" })
                Assert(!watchLib.Contains(forbidden, StringComparison.Ordinal),
                    $"WatchLibrary.cs must not contain hardcoded personal demo label '{forbidden}'.");

            string webProgram = StripComments(ReadRepo("src/HumankindArena.WebDashboard/Program.cs"));
            Assert(!webProgram.Contains("LateGame-0617", StringComparison.Ordinal) &&
                   !webProgram.Contains(@"X:\legacy\arena\runs", StringComparison.OrdinalIgnoreCase) &&
                   webProgram.Contains("/api/compare", StringComparison.Ordinal) &&
                   webProgram.Contains("/api/export/turns.csv", StringComparison.Ordinal) &&
                   webProgram.Contains("/api/export/llm-calls.csv", StringComparison.Ordinal) &&
                   webProgram.Contains("/api/export/tool-calls.csv", StringComparison.Ordinal),
                "WebDashboard/Program.cs must remove personal paths and expose /api/compare and all 3 CSV exports.");

            string recordWatch = ReadRepo("tools/Observer/Src/RecordWatchHuman.cs");
            Assert(recordWatch.Contains("HasAppeared", StringComparison.Ordinal) &&
                   recordWatch.Contains("IsDiscovered", StringComparison.Ordinal),
                "tools/Observer/Src/RecordWatchHuman.cs must enforce HasAppeared defense-in-depth alongside IsDiscovered.");

            string exposureLimits = ReadRepo("tools/PlayerDataAudit/ExposureLimitsPort.Rules.cs");
            Assert(!exposureLimits.Contains("\"CulturalOsmosisDto\", \"Details\"", StringComparison.Ordinal),
                "CulturalOsmosisDto.Details must remain strictly un-restricted in ExposureLimitsPort.Rules.cs.");
        });
    }
}
