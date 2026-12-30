using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-28r2 city-econ patch tests:
/// - F06 / E16: per-(GameId, LoadId, EmpireIndex) SeatObservationSequence isolates player-facing freshness labels
///   from cross-seat sampling cadence (4-seat differential invariance + no fallback to global ObservationSequence).
/// - F18: QueueExecution BatchBreakdown partitions [Applied], [Auto-enqueued prerequisites], [Pending/unverified],
///   [Unsubmitted remaining], and [Stop reason] cleanly without replaying applied items.
/// </summary>
public static class SR28r2CityEconPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR28r2-CEP-1: F06 SeatObservationSequence enforces 4-seat differential invariance and zero global fallback", () =>
        {
            string root = FindRepoRoot();
            string dtoSrc = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Contracts/EmpireCompleteHumanView.cs"));
            string obsSrc = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/PlayerObservation.cs"));
            string citySrc = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Map/MapCityLens.cs"));
            string hookSrc = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/SnapshotSyncHook.cs"));
            string singleSrc = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/SnapshotSyncHook.SingleSeat.cs"));
            Assert(dtoSrc.Contains("public long? SeatObservationSequence { get; set; }", StringComparison.Ordinal) &&
                   obsSrc.Contains("NextSeatSequence(string gameId, string loadId, int empireIndex)", StringComparison.Ordinal) &&
                   obsSrc.Contains("current.View.Meta.ObservationSequence = current.CaptureSequence;", StringComparison.Ordinal) &&
                   obsSrc.Contains("current.View.Meta.SeatObservationSequence = seatSeq;", StringComparison.Ordinal) &&
                   Regex.Matches(singleSrc, @"if \(own\?\.Meta != null\) own\.Meta\.LoadId = scope\.LoadId;").Count == 2 &&
                   Regex.Matches(hookSrc, @"if \(own\?\.Meta != null\) own\.Meta\.LoadId = scope\.LoadId;").Count == 1 &&
                   citySrc.Contains("m.SeatObservationSequence is long seatObsSeq", StringComparison.Ordinal) &&
                   !citySrc.Contains("m.ObservationSequence", StringComparison.Ordinal),
                "F06 contract mismatch across Contracts/PlayerObservation/SnapshotSyncHook/MapCityLens.");

            static EmpireCompleteHumanView CityView(long globalObs, long? seatObs) => new()
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "g", LoadId = "l", EmpireIndex = 0, Turn = 358, SandboxFrame = 528,
                    ObservationSequence = globalObs, SeatObservationSequence = seatObs,
                    IsAlive = true, NumberOfMajorEmpires = 4, WorldWidth = 64, WorldHeight = 40,
                    BridgeVersion = ArenaRelease.Current
                },
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    ExploredTerritories = new List<TerritoryCompleteState> { new() { TerritoryIndex = 42, OwnerEmpireIndex = 0 } },
                    ExploredHexTiles = new List<HexTileCompleteState>
                    {
                        new() { TileIndex = 856, TerritoryIndex = 42, Column = 24, Row = 13, VisibilityState = "LiveVisible" }
                    }
                },
                Settlements = new List<SettlementCompleteState>
                {
                    new()
                    {
                        SettlementGuid = 7267UL, Name = "Konstantiniyye", Status = "City",
                        MainTerritoryIndex = 42, TileIndex = 856, IsAbleToProduce = true,
                        AvailableConstructions = new List<AvailableConstructionDto>
                        {
                            new()
                            {
                                DefinitionName = "Extension_Base_IndustryDistrict",
                                LocalizedName = "Makers Quarter",
                                Category = "District",
                                IsAvailable = true,
                                IsPositionable = true,
                                ProductionCostExact = 120m,
                                VisibilityConstraint = "True",
                                VisibilityStatus = "Visible",
                                ValidPlacementTilesTotalCount = 1,
                                ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                                {
                                    new() { TileIndex = 856, TerritoryIndex = 42, Column = 24, Row = 13 }
                                }
                            }
                        }
                    }
                }
            };

            string beforeOtherSeats = LiveMapDatabase.ExecuteMapCity(CityView(92L, 1L), "7267", "Extension_Base_IndustryDistrict", false, false, null, 1);
            string afterOtherSeats = LiveMapDatabase.ExecuteMapCity(CityView(129L, 1L), "7267", "Extension_Base_IndustryDistrict", false, false, null, 1);
            Assert(beforeOtherSeats == afterOtherSeats &&
                   beforeOtherSeats.Contains("SeatObsSeq=`1`", StringComparison.Ordinal) &&
                   !beforeOtherSeats.Contains("ObsSeq=`92`", StringComparison.Ordinal) &&
                   !beforeOtherSeats.Contains("129", StringComparison.Ordinal),
                $"4-seat differential invariance failed:\nA={beforeOtherSeats}\nB={afterOtherSeats}");

            // Legacy archive guard: null SeatObservationSequence must NOT fall back to global ObservationSequence.
            string legacy = LiveMapDatabase.ExecuteMapCity(CityView(92L, null), "7267", "Extension_Base_IndustryDistrict", false, false, null, 1);
            Assert(!legacy.Contains("ObsSeq=", StringComparison.Ordinal) && !legacy.Contains("92", StringComparison.Ordinal),
                $"Legacy view leaked global ObservationSequence:\n{legacy}");
        });

        run("SR28r2-CEP-2: F18 QueueExecution BatchBreakdown partitions applied, auto-prereqs, pending, unsubmitted, and stop reason", () =>
        {
            static EmpireCompleteHumanView ResearchView(string[] names) => new()
            {
                Meta = new TurnMetaAndVictoryState
                {
                    BridgeVersion = "0.6.20", GameId = "sr28r2-g", LoadId = "sr28r2-l",
                    SeatObservationSequence=100,CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMilliseconds(100),
                    EmpireIndex = 0, NumberOfMajorEmpires = 4, Turn = 147, SandboxFrame = 100,
                    WorldWidth = 64, WorldHeight = 40, IsAlive = true
                },
                UnavailableSections = new List<string>(),
                EraAndCulture = new EraAndCultureState { CurrentEraIndex = 4 },
                Technology = new TechnologyCompleteState
                {
                    QueueObserved = true, QueueSource = ResearchVisibility.Department, QueueViewerEmpireIndex = 0,
                    QueueConstraints = new List<ResearchQueueLink>(),
                    Queue = new List<QueuedTechnologyDto>(),
                    AllTechnologies = names.Select(n => new TechnologyNodeDto
                    {
                        DefinitionName = n, LocalizedName = n, EraIndex = 4, State = "Available",
                        IsInQueue = false, IsEraLocked = false, Prerequisites = new List<string>()
                    }).ToList()
                }
            };

            string[] sr24aTechs = { "Technology_Era4_01", "Technology_Era3_01", "Technology_Era3_02", "Technology_Era3_04", "Technology_Era3_07" };
            var start = ResearchView(sr24aTechs);
            var locked = start.Technology.AllTechnologies.Single(t => t.DefinitionName == "Technology_Era4_01");
            locked.State = "LockedByTechnology";
            locked.Prerequisites = new List<string> { "Technology_Era3_04" };
            var plan = EditableQueueToolHandler.MakeQueuePlan(start, "sr28r2-batch", new Dictionary<string, string>
            {
                ["op"] = "add", ["techs"] = JsonSerializer.Serialize(sr24aTechs)
            }, research: true);
            var stopOut = EditableQueueToolHandler.ExecuteSteps(
                start, plan,
                check: (cur, cmd) =>
                {
                    EditableQueueToolHandler.ValidateResearchAddStep(cur, cmd.Parameters["technologyName"]);
                    return Task.CompletedTask;
                },
                submit: cmd => Task.FromResult(new GameActionResultDto
                {
                    ActionId = cmd.ActionId, ActionType = cmd.ActionType, Succeeded = true,
                    OrderType = "OrderEnqueueTechnology", OrderResponse = "Valid", PostOrderResponse="Valid", PostOrderResponseValue=1
                }),
                refresh: prev =>
                {
                    var next = JsonSerializer.Deserialize<EmpireCompleteHumanView>(JsonSerializer.Serialize(prev))!;
                    next.Meta.SandboxFrame = prev.Meta.SandboxFrame + 1;
                next.Meta.SeatObservationSequence=next.Meta.SandboxFrame;next.Meta.CapturedAtUtc=prev.Meta.CapturedAtUtc.AddMilliseconds(1);
                    string techName = plan.Orders[next.Technology.Queue.Count(q => q.DefinitionName != "Technology_Era3_04")].Parameters["technologyName"];
                    if (techName == "Technology_Era4_01" && !next.Technology.Queue.Any(q => q.DefinitionName == "Technology_Era3_04"))
                    {
                        next.Technology.Queue.Add(new QueuedTechnologyDto { QueueIndex = next.Technology.Queue.Count, DefinitionName = "Technology_Era3_04" });
                        next.Technology.AllTechnologies.Single(n => n.DefinitionName == "Technology_Era3_04").IsInQueue = true;
                    }
                    next.Technology.Queue.Add(new QueuedTechnologyDto { QueueIndex = next.Technology.Queue.Count, DefinitionName = techName });
                    next.Technology.AllTechnologies.Single(n => n.DefinitionName == techName).IsInQueue = true;
                    if (techName == "Technology_Era4_01")
                        next.Technology.QueueConstraints.Add(new ResearchQueueLink { Parent = "Technology_Era3_04", Child = "Technology_Era4_01" });
                    return Task.FromResult<EmpireCompleteHumanView?>(next);
                },
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(!stopOut.Succeeded && stopOut.ErrorCode == "AlreadyQueued" &&
                   stopOut.Feedback.Contains("BatchBreakdown: [Applied]=[Technology_Era4_01, Technology_Era3_01, Technology_Era3_02]", StringComparison.Ordinal) &&
                   stopOut.Feedback.Contains("[Auto-enqueued prerequisites]=[Technology_Era3_04]", StringComparison.Ordinal) &&
                   stopOut.Feedback.Contains("[Unsubmitted remaining]=[Technology_Era3_04, Technology_Era3_07]", StringComparison.Ordinal) &&
                   stopOut.Feedback.Contains("[Stop reason]=AlreadyQueued: Technology_Era3_04", StringComparison.Ordinal) &&
                   stopOut.Feedback.Contains("do not replay applied items", StringComparison.Ordinal),
                $"SR24A BatchBreakdown mismatch:\n{stopOut.Feedback}");

            // PendingOrUnverified mid-batch: step 1 applied, step 2 submitted & timed out, step 3 unsubmitted.
            string[] three = { "Technology_T01", "Technology_T02", "Technology_T03" };
            var pStart = ResearchView(three);
            var pPlan = EditableQueueToolHandler.MakeQueuePlan(pStart, "sr28r2-pend", new Dictionary<string, string>
            {
                ["op"] = "add", ["techs"] = JsonSerializer.Serialize(three)
            }, research: true);
            int sub = 0;
            var pendOut = EditableQueueToolHandler.ExecuteSteps(
                pStart, pPlan,
                check: (_, _) => Task.CompletedTask,
                submit: cmd => Task.FromResult(++sub == 1
                    ? new GameActionResultDto { ActionId = cmd.ActionId, ActionType = cmd.ActionType, Succeeded = true, OrderType = "OrderEnqueueTechnology", OrderResponse = "Valid", PostOrderResponse="Valid", PostOrderResponseValue=1 }
                    : new GameActionResultDto { ActionId = cmd.ActionId, ActionType = cmd.ActionType, Succeeded = false, IsTimeout = true, OrderResponse = "Timeout" }),
                refresh: prev =>
                {
                    var next = JsonSerializer.Deserialize<EmpireCompleteHumanView>(JsonSerializer.Serialize(prev))!;
                    next.Meta.SandboxFrame = prev.Meta.SandboxFrame + 1;
                next.Meta.SeatObservationSequence=next.Meta.SandboxFrame;next.Meta.CapturedAtUtc=prev.Meta.CapturedAtUtc.AddMilliseconds(1);
                    if (sub == 1)
                    {
                        next.Technology.Queue.Add(new QueuedTechnologyDto { QueueIndex = 0, DefinitionName = "Technology_T01" });
                        next.Technology.AllTechnologies.Single(n => n.DefinitionName == "Technology_T01").IsInQueue = true;
                    }
                    return Task.FromResult<EmpireCompleteHumanView?>(next);
                },
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(!pendOut.Succeeded && pendOut.ErrorCode == "PendingOrUnverified" &&
                   pendOut.Feedback.Contains("[Applied]=[Technology_T01]", StringComparison.Ordinal) &&
                   pendOut.Feedback.Contains("[Pending/unverified]=[Technology_T02]", StringComparison.Ordinal) &&
                   pendOut.Feedback.Contains("[Unsubmitted remaining]=[Technology_T03]", StringComparison.Ordinal) &&
                   pendOut.Feedback.Contains("[Stop reason]=PendingOrUnverified: Technology_T02", StringComparison.Ordinal),
                $"PendingOrUnverified BatchBreakdown mismatch:\n{pendOut.Feedback}");
        });

        run("SR28r2-CEP-3: modified/created SR-28r2 city-econ files satisfy EOL, BOM, line caps, braces, and purity", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int Cap)[]
            {
                ("src/HumankindArena.Contracts/EmpireCompleteHumanView.cs", 250),
                ("src/HumankindLLMBridge/Extractors/PlayerObservation.cs", 220),
                ("src/HumankindArena.CliHost/Map/MapCityLens.cs", 860),
                ("src/HumankindArena.Orchestrator/Tools/Queues/QueueExecution.cs", 520),
                ("src/HumankindArena.Orchestrator/Tests/SR23r2CityCacheTests.cs", 400),
                ("src/HumankindArena.Orchestrator/Tests/SR28r2CityEconPatchTests.cs", 260)
            };
            foreach (var (rel, cap) in targets)
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), $"{rel} has UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                Assert(!raw.Contains('\r'), $"{rel} must remain pure LF.");
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= cap, $"{rel} exceeded line cap: {lines}/{cap}.");
                string code = StripCommentsAndStrings(raw);
                Assert(code.Count(c => c == '{') == code.Count(c => c == '}'), $"{rel} has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), $"{rel} has ?? 0.");
                Assert(!Regex.IsMatch(code, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant), $"{rel} has empty catch.");
            }
        });
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(source, @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("SR28r2CityEconPatchTests assertion failed: " + message);
    }
}
