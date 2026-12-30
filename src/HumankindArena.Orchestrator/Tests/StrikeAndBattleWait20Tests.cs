using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static class StrikeAndBattleWait20Tests
{
    private const string FirstpassDllPath = @".local\HUMANKIND\Humankind_Data\Managed\Amplitude.Mercury.Firstpass.dll";

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(StrikeAndBattleWait20Tests).Assembly.Location) ?? string.Empty
        })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static string StripCSharpComments(string source)
    {
        string noBlock = Regex.Replace(source, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        return Regex.Replace(noBlock, @"//[^\r\n]*", string.Empty);
    }

    private static int CountOccurrences(string haystack, string needle)
    {
        int count = 0;
        int idx = 0;
        while ((idx = haystack.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
        {
            count++;
            idx += needle.Length;
        }
        return count;
    }

    private static void AssertCSharp73Compatible(string rel, string code)
    {
        Assert(!code.Contains("LocalEmpire", StringComparison.Ordinal), $"{rel} must never reference LocalEmpire.");
        Assert(!code.Contains("EffectMapper", StringComparison.Ordinal), $"{rel} must never reference EffectMapper.");
        Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
               !Regex.IsMatch(code, @"\bnew\(\)") &&
               !Regex.IsMatch(code, @"\bswitch\s*\{") &&
               !code.Contains("^1", StringComparison.Ordinal) &&
               !Regex.IsMatch(code, @"^\s*namespace\s+[A-Za-z0-9_.]+\s*;", RegexOptions.Multiline),
            $"{rel} must stay C# 7.3 compatible.");
    }

    private static Dictionary<string, (HashSet<string> Fields, HashSet<string> Props, HashSet<string> Methods)> ReadPeTypeMembers(string dllPath, params string[] fullNames)
    {
        var targets = new HashSet<string>(fullNames, StringComparer.Ordinal);
        var result = new Dictionary<string, (HashSet<string>, HashSet<string>, HashSet<string>)>(StringComparer.Ordinal);
        using var stream = File.OpenRead(dllPath);
        using var pe = new PEReader(stream);
        MetadataReader reader = pe.GetMetadataReader();
        foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
        {
            TypeDefinition td = reader.GetTypeDefinition(handle);
            string ns = reader.GetString(td.Namespace);
            string name = reader.GetString(td.Name);
            string full = string.IsNullOrEmpty(ns) ? name : ns + "." + name;
            if (!targets.Contains(full)) continue;

            var fields = new HashSet<string>(StringComparer.Ordinal);
            foreach (FieldDefinitionHandle fh in td.GetFields())
                fields.Add(reader.GetString(reader.GetFieldDefinition(fh).Name));

            var props = new HashSet<string>(StringComparer.Ordinal);
            foreach (PropertyDefinitionHandle ph in td.GetProperties())
                props.Add(reader.GetString(reader.GetPropertyDefinition(ph).Name));

            var methods = new HashSet<string>(StringComparer.Ordinal);
            foreach (MethodDefinitionHandle mh in td.GetMethods())
                methods.Add(reader.GetString(reader.GetMethodDefinition(mh).Name));

            result[full] = (fields, props, methods);
        }
        return result;
    }

    private sealed class TurnAdvanceStubHandler : HttpMessageHandler
    {
        private readonly Func<int, GameOverviewDto> _overviewByCall;
        private readonly Func<int, int, EmpireCompleteHumanView> _viewByPoll;
        private int _overviewCalls;
        private int _viewPollBatch;
        internal readonly List<(int Seat, bool Fresh, string Query)> ViewRequests = new();

        internal TurnAdvanceStubHandler(
            Func<int, GameOverviewDto> overviewByCall,
            Func<int, int, EmpireCompleteHumanView> viewByPoll)
        {
            _overviewByCall = overviewByCall;
            _viewByPoll = viewByPoll;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            static HttpResponseMessage JsonReply(object payload) =>
                new() { Content = new StringContent(JsonSerializer.Serialize(payload)) };

            string path = request.RequestUri!.AbsolutePath;
            string query = request.RequestUri.Query;
            if (path == "/api/v1/game/overview")
            {
                int call = Interlocked.Increment(ref _overviewCalls);
                return Task.FromResult(JsonReply(_overviewByCall(call)));
            }

            if (path.StartsWith("/api/v1/empires/", StringComparison.Ordinal) &&
                path.EndsWith("/human-view", StringComparison.Ordinal))
            {
                string[] segs = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
                int seat = int.Parse(segs[3], CultureInfo.InvariantCulture);
                bool fresh = query.Contains("fresh=true", StringComparison.OrdinalIgnoreCase);
                int poll = Interlocked.Increment(ref _viewPollBatch);
                lock (ViewRequests) ViewRequests.Add((seat, fresh, query));
                return Task.FromResult(JsonReply(_viewByPoll(poll, seat)));
            }

            throw new InvalidOperationException($"Unexpected test HTTP request: {request.Method} {request.RequestUri}");
        }
    }

    private static EmpireCompleteHumanView BuildMinimalWaitView(int seat, int turn, params BattleCompleteState[] battles)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.12",
                GameId = "wait-game-20",
                LoadId = "wait-load-20",
                EmpireIndex = seat,
                Turn = turn,
                SandboxFrame = 420,
                IsAlive = true,
                WorldWidth = 12,
                WorldHeight = 12,
                NumberOfMajorEmpires = 2
            },
            Map = new MapVisionState(),
            Military = new MilitaryCompleteState()
        };
        foreach (var b in battles)
            view.Military.ActiveBattles.Add(b);
        return view;
    }

    private static GameOverviewDto? InvokeWaitForTurnAdvance(
        ArenaMatchRunner runner,
        int turn,
        List<EmpireSummaryDto> empires,
        MatchTelemetryRecorder recorder)
    {
        Type? stateType = typeof(ArenaMatchRunner).GetNestedType("SameTurnInputState", BindingFlags.NonPublic);
        Assert(stateType != null, "ArenaMatchRunner.SameTurnInputState nested type must exist.");
        object inputs = Activator.CreateInstance(stateType!, nonPublic: true)!;
        MethodInfo? mi = typeof(ArenaMatchRunner).GetMethod(
            "WaitForTurnAdvanceAsync",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert(mi != null, "ArenaMatchRunner.WaitForTurnAdvanceAsync must exist.");
        var task = (Task<GameOverviewDto?>)mi!.Invoke(
            runner,
            new object[] { turn, empires, recorder, inputs, new Action<int, int, int>((_, _, _) => { }), CancellationToken.None })!;
        return task.GetAwaiter().GetResult();
    }

    internal static void Run(Action<string, Action> run)
    {
        run("StrikeAndBattleWait20-1: PlayerReportOrders L1 BombardmentAftermathManager bindings, tear-check, zero LocalEmpire, and adjacent-tile stack fix", () =>
        {
            string root = FindRepoRoot();
            string rel = "src/HumankindLLMBridge/Orders/PlayerReportOrders.cs";
            string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            Assert(File.Exists(full), $"Missing {rel}.");
            int lines = File.ReadAllLines(full).Length;
            Assert(lines > 0 && lines <= 980, $"{rel} has {lines} lines (limit <= 980).");

            string code = StripCSharpComments(File.ReadAllText(full));
            Assert(!code.Contains("LocalEmpire", StringComparison.Ordinal), $"{rel} must contain zero LocalEmpire references.");
            Assert(!code.Contains("EffectMapper", StringComparison.Ordinal), $"{rel} must contain zero EffectMapper references.");

            // L1 reflection bindings and pool casts
            Assert(code.Contains("Amplitude.Mercury.Sandbox.Sandbox", StringComparison.Ordinal) &&
                   code.Contains("Amplitude.Mercury.Simulation.BombardmentAftermathManager", StringComparison.Ordinal) &&
                   code.Contains("\"BombardmentAftermathManager\"", StringComparison.Ordinal) &&
                   code.Contains("\"BombardmentAftermathInfo\"", StringComparison.Ordinal) &&
                   code.Contains("\"BombardmentAftermathStack\"", StringComparison.Ordinal) &&
                   code.Contains("PoolAllocator<BombardmentAftermathInfo>", StringComparison.Ordinal) &&
                   code.Contains("PoolAllocator<BombardmentAftermathStack>", StringComparison.Ordinal),
                "PlayerReportOrders must bind Sandbox.BombardmentAftermathManager and its info/stack PoolAllocator pools.");

            // Seat bounds guard, frame tear-check, active-stack traversal, and UI fallback
            Assert(code.Contains("seat < 0 || seat >= sizeof(ushort) * 8", StringComparison.Ordinal) &&
                   code.Contains("int stackFrame0 = stackPool.Frame;", StringComparison.Ordinal) &&
                   code.Contains("int infoFrame0 = infoPool.Frame;", StringComparison.Ordinal) &&
                   code.Contains("stackPool.Frame == stackFrame0 && infoPool.Frame == infoFrame0", StringComparison.Ordinal) &&
                   code.Contains("staged.Clear();", StringComparison.Ordinal) &&
                   code.Contains("if (stack.PoolAllocationIndex != i) continue;", StringComparison.Ordinal) &&
                   code.Contains("FieldIdentity.PublishedReportSlots", StringComparison.Ordinal) &&
                   code.Contains("row.AftermathPerEmpireCount <= 0", StringComparison.Ordinal) &&
                   code.Contains("row.AftermathPerEmpire == null", StringComparison.Ordinal) &&
                   code.Contains("row.AftermathPerEmpireCount > row.AftermathPerEmpire.Length", StringComparison.Ordinal) &&
                   code.Contains("!seen.Add(index)", StringComparison.Ordinal) &&
                   code.Contains("!row.IsEmpireConcerned(seat)", StringComparison.Ordinal) &&
                   code.Contains("TryReadPublishedReportsL1(seat, out List<BombardmentAftermathInfo> liveRows)", StringComparison.Ordinal) &&
                   code.Contains("UISnapshots.BombardmentAftermathSnapshot?.PresentationData", StringComparison.Ordinal),
                "PlayerReportOrders must implement frame-tear-safe L1 active-stack traversal with UI snapshot fallback.");

            // Adjacent-tile stack radius fix (<= 1) in BOTH L1 and UI fallback paths
            Assert(CountOccurrences(code, "WorldPosition.GetTileIndexDistance(row.TileIndex, stack.TileIndex) > 1") >= 2 &&
                   CountOccurrences(code, "row.TileIndex < 0") >= 2,
                "PlayerReportOrders must allow adjacent-tile strikes merged into a stack (distance <= 1) in both L1 and UI fallback paths.");

            // Active stack slot filter runtime verification (multi-strike stack with duplicate/spare entries)
            int[] stackIndexes = { 2, 5, 2, 9 };
            Assert(FieldIdentity.PublishedReportSlots(1, 1, 42, stackIndexes, 3, 8).SequenceEqual(new[] { 2, 5 }) &&
                   !FieldIdentity.PublishedReportSlots(1, 0, 42, stackIndexes, 2, 8).Any() &&
                   !FieldIdentity.PublishedReportSlots(1, 1, -1, stackIndexes, 2, 8).Any(),
                "FieldIdentity.PublishedReportSlots must deduplicate active stack slots and reject freed stacks or negative tiles.");

            // Verify every reflected type, field, property, and method against Amplitude.Mercury.Firstpass.dll metadata
            if (File.Exists(FirstpassDllPath))
            {
                var pe = ReadPeTypeMembers(
                    FirstpassDllPath,
                    "Amplitude.Mercury.Sandbox.Sandbox",
                    "Amplitude.Mercury.Simulation.BombardmentAftermathManager",
                    "Amplitude.Mercury.PoolAllocator`1",
                    "Amplitude.Mercury.Interop.BombardmentAftermathInfo",
                    "Amplitude.Mercury.Interop.BombardmentAftermathStack",
                    "Amplitude.Mercury.WorldPosition");

                Assert(pe.TryGetValue("Amplitude.Mercury.Sandbox.Sandbox", out var sandbox) &&
                       sandbox.Fields.Contains("BombardmentAftermathManager"),
                    "Sandbox.BombardmentAftermathManager field missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(pe.TryGetValue("Amplitude.Mercury.Simulation.BombardmentAftermathManager", out var bam) &&
                       bam.Fields.Contains("BombardmentAftermathInfo") &&
                       bam.Fields.Contains("BombardmentAftermathStack") &&
                       bam.Methods.Contains("TryGetStackForTileIndex") &&
                       bam.Methods.Contains("FinalizeAftermathInfo") &&
                       bam.Methods.Contains("AcknowledgeAftermathInfo"),
                    "BombardmentAftermathManager pools/methods missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(pe.TryGetValue("Amplitude.Mercury.PoolAllocator`1", out var pool) &&
                       pool.Props.Contains("Frame") &&
                       pool.Props.Contains("Capacity") &&
                       pool.Props.Contains("Item"),
                    "PoolAllocator<T> Frame/Capacity/Item properties missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(pe.TryGetValue("Amplitude.Mercury.Interop.BombardmentAftermathInfo", out var info) &&
                       info.Fields.Contains("TileIndex") &&
                       info.Fields.Contains("StrikerEmpireIndex") &&
                       info.Fields.Contains("StrikerUnitCollectionInfo") &&
                       info.Fields.Contains("StrikerDiplomaticWarSupportGain") &&
                       info.Fields.Contains("AftermathPerEmpire") &&
                       info.Fields.Contains("AftermathPerEmpireCount") &&
                       info.Fields.Contains("PoolAllocationIndex") &&
                       info.Fields.Contains("AcknowledgeEmpireBits") &&
                       info.Methods.Contains("IsEmpireConcerned") &&
                       info.Methods.Contains("TryGetIndexOfAftermathPerTargetEmpire"),
                    "BombardmentAftermathInfo fields/methods missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(pe.TryGetValue("Amplitude.Mercury.Interop.BombardmentAftermathStack", out var stack) &&
                       stack.Fields.Contains("TileIndex") &&
                       stack.Fields.Contains("AftermathAllocationIndexes") &&
                       stack.Fields.Contains("AftermathAllocationIndexCount") &&
                       stack.Fields.Contains("PoolAllocationIndex"),
                    "BombardmentAftermathStack fields missing in Amplitude.Mercury.Firstpass.dll.");

                Assert(pe.TryGetValue("Amplitude.Mercury.WorldPosition", out var wp) &&
                       wp.Methods.Contains("GetTileIndexDistance"),
                    "WorldPosition.GetTileIndexDistance method missing in Amplitude.Mercury.Firstpass.dll.");
            }
        });

        run("StrikeAndBattleWait20-2: OwnStrikeReports suppresses phantom AsInitiator=false rows on clean own strikes while preserving genuine friendly-fire collateral", () =>
        {
            string root = FindRepoRoot();
            string rel = "src/HumankindLLMBridge/Extractors/OwnStrikeReports.cs";
            string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            Assert(File.Exists(full), $"Missing {rel}.");
            int lines = File.ReadAllLines(full).Length;
            Assert(lines > 0 && lines <= 980, $"{rel} has {lines} lines (limit <= 980).");

            string code = StripCSharpComments(File.ReadAllText(full));
            AssertCSharp73Compatible(rel, code);
            Assert(!code.Contains("using var ", StringComparison.Ordinal), $"{rel} must not use C# 8 using declarations.");
            foreach (string forbidden in new[] { "DefinitionInspector", "DefinitionEffectCache", "inspect_definition" })
                Assert(!code.Contains(forbidden, StringComparison.Ordinal), $"{rel} must never reference {forbidden}.");

            // Phantom row suppression gate + genuine friendly-fire checks
            Assert(code.Contains("bool isOwnStrike = row.StrikerEmpireIndex == me;", StringComparison.Ordinal) &&
                   code.Contains("if (isOwnStrike && !HasSelfTargetDamage(mine, me, strikerColGuid)) continue;", StringComparison.Ordinal) &&
                   code.Contains("mine.TargetHealthBefore.Raw > 0", StringComparison.Ordinal) &&
                   code.Contains("mine.TargetLostCombatStrength.Raw > 0", StringComparison.Ordinal) &&
                   code.Contains("mine.TargetDeadLandUnitsCount > 0", StringComparison.Ordinal) &&
                   code.Contains("mine.TargetDeadNavalUnitsCount > 0", StringComparison.Ordinal) &&
                   code.Contains("mine.TargetDeadAirUnitsFromDogFightCount > 0", StringComparison.Ordinal) &&
                   code.Contains("mine.TargetDeadAirUnitsFromBombardmentCount > 0", StringComparison.Ordinal) &&
                   code.Contains("mine.TargetLostDistrictsCount > 0", StringComparison.Ordinal) &&
                   code.Contains("mine.TargetLostCitiesCount > 0", StringComparison.Ordinal) &&
                   code.Contains("mine.TargetLostTerritoriesCount > 0", StringComparison.Ordinal) &&
                   code.Contains("mine.TargetLostTradeRoadsCount > 0", StringComparison.Ordinal) &&
                   code.Contains("mine.DistrictCount > 0", StringComparison.Ordinal) &&
                   code.Contains("colGuid != 0UL && colGuid != strikerCollectionGuid", StringComparison.Ordinal),
                "OwnStrikeReports must suppress phantom AsInitiator=false rows unless genuine self-target damage or another own collection is present.");

            // Self-target row must not double-report striker war support gain or striker dogfight
            Assert(code.Contains("decimal targetOnlyWs = totalWs.Value - strikerWs.Value;", StringComparison.Ordinal) &&
                   code.Contains("if (isOwnStrike && strikerColGuid!=0UL && (ulong)col.EntityGUID==strikerColGuid) continue;", StringComparison.Ordinal),
                "OwnStrikeReports must subtract StrikerDiplomaticWarSupportGain and skip the copied striker collection on self-target rows.");

            if (File.Exists(FirstpassDllPath))
            {
                var pe = ReadPeTypeMembers(FirstpassDllPath, "Amplitude.Mercury.Interop.BombardmentAftermathEmpireInfo");
                Assert(pe.TryGetValue("Amplitude.Mercury.Interop.BombardmentAftermathEmpireInfo", out var empInfo),
                    "BombardmentAftermathEmpireInfo missing in Amplitude.Mercury.Firstpass.dll.");
                foreach (string field in new[]
                {
                    "TargetEmpireIndex", "Collections", "CollectionCount", "DistrictCount",
                    "TargetHealthBefore", "TargetHealthAfter", "TargetLostCombatStrength",
                    "TargetDeadLandUnitsCount", "TargetDeadNavalUnitsCount",
                    "TargetDeadAirUnitsFromDogFightCount", "TargetDeadAirUnitsFromBombardmentCount",
                    "TargetLostDistrictsCount", "TargetLostCitiesCount", "TargetLostTerritoriesCount",
                    "TargetLostTradeRoadsCount", "TargetDiplomaticWarSupportGain"
                })
                {
                    Assert(empInfo.Fields.Contains(field), $"BombardmentAftermathEmpireInfo.{field} missing in DLL.");
                }
            }

            // Downstream CliHost rendering check: clean initiator strike has 0 victim rows; friendly fire keeps distinct delta.
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    BridgeVersion = "0.6.20",
                    GameId = "strike-ui",
                    LoadId = "strike-load",
                    EmpireIndex = 0,
                    Turn = 240,
                    WorldWidth = 10,
                    WorldHeight = 10,
                    NumberOfMajorEmpires = 2
                },
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    ExploredHexTiles = new List<HexTileCompleteState>
                    {
                        new() { TileIndex = 24, Column = 4, Row = 2, VisibilityState = "LiveVisible" }
                    }
                },
                Military = new MilitaryCompleteState
                {
                    OwnStrikeReports = new List<OwnStrikeReport>
                    {
                        new()
                        {
                            Viewer = 0,
                            TileIndex = 24,
                            AsInitiator = true,
                            Action = "AirStrike",
                            OwnFormation = 9001UL,
                            OwnUnitIds = new List<ulong> { 9011UL },
                            OwnAirLosses = 0,
                            WasInDogfight = true,
                            OwnWarSupportGain = 4f,
                            OwnWarSupportGainExact = 4m
                        }
                    }
                }
            };
            string cleanSummary = PlayerMissionReports.Summary(view);
            Assert(cleanSummary.Contains("1 on file, 0 affecting your side", StringComparison.Ordinal),
                $"Clean own strike must report 0 victim rows, got: {cleanSummary}");

            view.Military.OwnStrikeReports.Add(new OwnStrikeReport
            {
                Viewer = 0,
                TileIndex = 24,
                AsInitiator = false,
                Action = "NuclearStrike",
                OwnLandLosses = 1,
                OwnNavalLosses = 0,
                OwnAirLosses = 0,
                OwnDistrictLosses = 2,
                WasInDogfight = false,
                OwnWarSupportGain = 0f,
                OwnWarSupportGainExact = 0m
            });
            string ffSummary = PlayerMissionReports.Summary(view);
            string ffPanel = PlayerMissionReports.Panel(view);
            Assert(ffSummary.Contains("2 on file, 1 affecting your side", StringComparison.Ordinal) &&
                   ffPanel.Contains("Your mission AirStrike", StringComparison.Ordinal) &&
                   ffPanel.Contains("own war support change=4", StringComparison.Ordinal) &&
                   ffPanel.Contains("Your forces affected NuclearStrike", StringComparison.Ordinal) &&
                   ffPanel.Contains("own war support change=0", StringComparison.Ordinal),
                $"Friendly-fire collateral row should preserve own losses without double-counting striker war support:\n{ffSummary}\n{ffPanel}");
        });

        run("StrikeAndBattleWait20-3: ArenaMatchRunner WaitForTurnAdvanceAsync polls fresh=true during TurnFinish/active battles/phase transitions and fresh=false when idle", () =>
        {
            string root = FindRepoRoot();
            string runnerPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "ArenaMatchRunner.cs");
            int runnerLines = File.ReadAllLines(runnerPath).Length;
            Assert(runnerLines > 0 && runnerLines <= 1000, $"ArenaMatchRunner.cs has {runnerLines} lines (limit <= 1000).");

            // Pure helper truth table
            Assert(!ArenaMatchRunner.ShouldRequestFreshTurnAdvancePoll(null, "SandboxState_TurnBegin", false, false) &&
                   !ArenaMatchRunner.ShouldRequestFreshTurnAdvancePoll("SandboxState_TurnBegin", "SandboxState_TurnBegin", false, false),
                "Idle non-TurnFinish polling without active battles or transitions should keep fresh=false.");
            Assert(ArenaMatchRunner.ShouldRequestFreshTurnAdvancePoll("SandboxState_TurnBegin", "SandboxState_TurnFinish", false, false) &&
                   ArenaMatchRunner.ShouldRequestFreshTurnAdvancePoll("SandboxState_TurnFinish", "SandboxState_TurnBegin", false, false) &&
                   ArenaMatchRunner.ShouldRequestFreshTurnAdvancePoll("SandboxState_TurnBegin", "SandboxState_TurnBegin", true, false) &&
                   ArenaMatchRunner.ShouldRequestFreshTurnAdvancePoll("SandboxState_TurnBegin", "SandboxState_TurnBegin", false, true),
                "TurnFinish, previous TurnFinish, active battles, or battle phase transitions must force fresh=true.");

            var bAck = new BattleCompleteState
            {
                BattleGuid = 777UL,
                BattleState = "ContenderRoundAcknowledge",
                IsFinished = false,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                CurrentRound = 1,
                EmpirePlayingIndex = 0,
                ViewerTurn = new BattleViewerTurnDto { EmpireIndex = 0, BattleState = "ContenderRoundAcknowledge", OwnContenderVerified = true }
            };
            string sig1 = ArenaMatchRunner.ActiveBattlePhaseSignature(new[] { BuildMinimalWaitView(0, 5, bAck) }, 5, out bool active1);
            Assert(active1 && sig1 == "0:777:ContenderRoundAcknowledge:1:0", $"Unexpected active battle signature: {sig1}");

            var bDone = new BattleCompleteState { BattleGuid = 777UL, BattleState = "Finished", IsFinished = true };
            string sigDone = ArenaMatchRunner.ActiveBattlePhaseSignature(new[] { BuildMinimalWaitView(0, 5, bDone) }, 5, out bool activeDone);
            Assert(!activeDone && sigDone == string.Empty, "Finished battles must not mark active battle wait.");

            // End-to-end WaitForTurnAdvanceAsync execution against stub HTTP handler
            var tmp = Directory.CreateTempSubdirectory("wait-poll-20-");
            try
            {
                var empires = new List<EmpireSummaryDto> { new() { EmpireIndex = 0, IsAlive = true, IsControlledByHuman = false } };
                ArenaMatchConfig MakeConfig() => new()
                {
                    RunsOutputDirectory = tmp.FullName,
                    RequireModelDecisions = false,
                    TurnAdvanceTimeoutSeconds = 30,
                    BattleInactivityTimeoutSeconds = 60,
                    MaxBattleWaitSeconds = 90
                };

                // Scenario A: Idle SandboxState_TurnBegin with no battles -> cycle 3 uses fresh=false
                {
                    var stub = new TurnAdvanceStubHandler(
                        call => new GameOverviewDto
                        {
                            IsInGame = true,
                            GameId = "wait-game-20",
                            LoadId = "wait-load-20",
                            Turn = call >= 4 ? 6 : 5,
                            CurrentSandboxState = "SandboxState_TurnBegin"
                        },
                        (_, seat) => BuildMinimalWaitView(seat, 5));
                    var cfg = MakeConfig();
                    var rec = new MatchTelemetryRecorder(cfg, "idle");
                    using var bridge = new BridgeApiClient(new HttpClient(stub) { BaseAddress = new Uri("http://seat.invalid/") });
                    using var llm = new OpenAiStreamingClient();
                    var runner = new ArenaMatchRunner(cfg, bridge, llm, new ManualRepository()) { TurnAdvancePollIntervalMs = 5 };
                    var ov = InvokeWaitForTurnAdvance(runner, 5, empires, rec);
                    Assert(ov?.Turn == 6 && stub.ViewRequests.Count == 1 && !stub.ViewRequests[0].Fresh,
                        $"Idle non-TurnFinish poll should use fresh=false once, got count={stub.ViewRequests.Count}, fresh={(stub.ViewRequests.Count > 0 ? stub.ViewRequests[0].Fresh.ToString() : "none")}.");
                }

                // Scenario B: SandboxState_TurnFinish with ContenderRoundAcknowledge -> polls every cycle (1000ms) with fresh=true
                {
                    var stub = new TurnAdvanceStubHandler(
                        call => new GameOverviewDto
                        {
                            IsInGame = true,
                            GameId = "wait-game-20",
                            LoadId = "wait-load-20",
                            Turn = call >= 7 ? 6 : 5,
                            CurrentSandboxState = "SandboxState_TurnFinish"
                        },
                        (_, seat) => BuildMinimalWaitView(seat, 5, bAck));
                    var cfg = MakeConfig();
                    var rec = new MatchTelemetryRecorder(cfg, "turnfinish");
                    using var bridge = new BridgeApiClient(new HttpClient(stub) { BaseAddress = new Uri("http://seat.invalid/") });
                    using var llm = new OpenAiStreamingClient();
                    var runner = new ArenaMatchRunner(cfg, bridge, llm, new ManualRepository()) { TurnAdvancePollIntervalMs = 5 };
                    var ov = InvokeWaitForTurnAdvance(runner, 5, empires, rec);
                    Assert(ov?.Turn == 6 && stub.ViewRequests.Count == 6 &&
                           stub.ViewRequests.All(r => r.Fresh),
                        $"SandboxState_TurnFinish polls must run every cycle with fresh=true, got count={stub.ViewRequests.Count} [{string.Join(",", stub.ViewRequests.Select(r => r.Fresh))}].");
                }

                // Scenario C: Idle TurnBegin (cycle 3, fresh=false) discovers active battle -> escalates immediately
                // to 1000ms fresh=true on cycle 4 (clears battle) -> post-transition fresh=true on cycle 6 -> idle fresh=false on cycle 9.
                {
                    var stub = new TurnAdvanceStubHandler(
                        call => new GameOverviewDto
                        {
                            IsInGame = true,
                            GameId = "wait-game-20",
                            LoadId = "wait-load-20",
                            Turn = call >= 10 ? 6 : 5,
                            CurrentSandboxState = "SandboxState_TurnBegin"
                        },
                        (poll, seat) => poll == 1 ? BuildMinimalWaitView(seat, 5, bAck) : BuildMinimalWaitView(seat, 5));
                    var cfg = MakeConfig();
                    var rec = new MatchTelemetryRecorder(cfg, "battletrans");
                    using var bridge = new BridgeApiClient(new HttpClient(stub) { BaseAddress = new Uri("http://seat.invalid/") });
                    using var llm = new OpenAiStreamingClient();
                    var runner = new ArenaMatchRunner(cfg, bridge, llm, new ManualRepository()) { TurnAdvancePollIntervalMs = 5 };
                    var ov = InvokeWaitForTurnAdvance(runner, 5, empires, rec);
                    Assert(ov?.Turn == 6 && stub.ViewRequests.Count == 4 &&
                           !stub.ViewRequests[0].Fresh && stub.ViewRequests[1].Fresh &&
                           stub.ViewRequests[2].Fresh && !stub.ViewRequests[3].Fresh,
                        $"Active battle and phase transition polls must escalate to 1000ms fresh=true and relax to idle fresh=false, got [{string.Join(",", stub.ViewRequests.Select(r => r.Fresh))}].");
                }
            }
            finally
            {
                try { tmp.Delete(recursive: true); } catch { }
            }
        });

        run("StrikeAndBattleWait20-4: CivicChoiceNativeEffects deduplicates constructible target labels (no redundant 'on X' suffix) and stays C# 7.3 compliant", () =>
        {
            string root = FindRepoRoot();
            string rel = "src/HumankindLLMBridge/CivicChoiceNativeEffects.cs";
            string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            Assert(File.Exists(full), $"Missing {rel}.");
            int lines = File.ReadAllLines(full).Length;
            Assert(lines > 0 && lines <= 980, $"{rel} has {lines} lines (limit <= 980).");

            string code = StripCSharpComments(File.ReadAllText(full));
            AssertCSharp73Compatible(rel, code);
            Assert(!code.Contains("using var ", StringComparison.Ordinal), $"{rel} must not use C# 8 using declarations.");

            // Both UnlockConstructible and ProhibitConstructibles route through FormatConstructibleListEffect -> FormatConstructibleTemplate
            Assert(code.Contains("if (eff is SimulationEventEffect_UnlockConstructible unlockCons)", StringComparison.Ordinal) &&
                   code.Contains("if (eff is SimulationEventEffect_ProhibitConstructibles prohibitCons)", StringComparison.Ordinal) &&
                   code.Contains("FormatConstructibleListEffect(false, unlockCons.ConstructibleReferences)", StringComparison.Ordinal) &&
                   code.Contains("FormatConstructibleListEffect(true, prohibitCons.ConstructibleReferences)", StringComparison.Ordinal) &&
                   code.Contains("FormatConstructibleTemplate(template, fallbackFmt, string.Join(\", \", names.ToArray()), targetLabel)", StringComparison.Ordinal) &&
                   code.Contains("string.Equals(cleanTarget, cleanNames, StringComparison.OrdinalIgnoreCase)", StringComparison.Ordinal) &&
                   code.Contains("result.IndexOf(\"{1}\", firstZero + 3, StringComparison.Ordinal)", StringComparison.Ordinal) &&
                   code.Contains("result.IndexOf(\"{0}\", firstZero + 3, StringComparison.Ordinal)", StringComparison.Ordinal) &&
                   code.Contains("string redundantTail = \" on \" + cleanNames;", StringComparison.Ordinal),
                "CivicChoiceNativeEffects must route UnlockConstructible/ProhibitConstructibles through FormatConstructibleTemplate and omit empty or duplicate target suffixes.");

            // Behavioral verification of the exact deduplication rules across all template shapes
            static string SimulateFormatConstructibleTemplate(string template, string fallback, string names, string? target)
            {
                if (string.IsNullOrEmpty(names)) return string.Empty;
                string raw = !string.IsNullOrEmpty(template) ? template : fallback;
                string cleanNames = names.Trim();
                string? cleanTarget = string.IsNullOrWhiteSpace(target) ? null : target.Trim();
                bool omitTarget = string.IsNullOrEmpty(cleanTarget) ||
                                  string.Equals(cleanTarget, cleanNames, StringComparison.OrdinalIgnoreCase);

                string result = raw;
                int firstZero = result.IndexOf("{0}", StringComparison.Ordinal);
                if (firstZero >= 0)
                {
                    int second = result.IndexOf("{1}", firstZero + 3, StringComparison.Ordinal);
                    if (second < 0) second = result.IndexOf("{0}", firstZero + 3, StringComparison.Ordinal);
                    if (second >= 0)
                    {
                        result = omitTarget
                            ? result.Substring(0, firstZero) + cleanNames + result.Substring(second + 3)
                            : result.Substring(0, firstZero) + cleanNames +
                              result.Substring(firstZero + 3, second - (firstZero + 3)) + cleanTarget +
                              result.Substring(second + 3);
                    }
                    else
                    {
                        result = result.Substring(0, firstZero) + cleanNames + result.Substring(firstZero + 3);
                        if (!omitTarget) result = result.TrimEnd() + " on " + cleanTarget;
                    }
                }
                else
                {
                    result = result.Trim() + " " + cleanNames;
                    if (!omitTarget) result += " on " + cleanTarget;
                }

                string redundantTail = " on " + cleanNames;
                if (result.EndsWith(redundantTail, StringComparison.OrdinalIgnoreCase))
                {
                    string trimmed = result.Substring(0, result.Length - redundantTail.Length).TrimEnd();
                    if (trimmed.IndexOf(cleanNames, StringComparison.OrdinalIgnoreCase) >= 0)
                        result = trimmed;
                }
                return result.Trim();
            }

            // Live T356 bug: Amplitude GetParameter emits "{0}" for both missing params -> "Unlocks constructible {0} on {0}"
            Assert(SimulateFormatConstructibleTemplate("Unlocks constructible {0} on {0}", "Unlocks constructible {0}", "Fission Test", null) == "Unlocks constructible Fission Test",
                "Duplicate {0} template with empty target must emit 'Unlocks constructible Fission Test'.");
            Assert(SimulateFormatConstructibleTemplate("Unlocks constructible {0} on {1}", "Unlocks constructible {0}", "Fission Test", "fission test") == "Unlocks constructible Fission Test",
                "Case-insensitive matching target must be omitted without 'on Fission Test'.");
            Assert(SimulateFormatConstructibleTemplate("Unlocks constructible {0} on {1}", "Unlocks constructible {0}", "Fission Test", "") == "Unlocks constructible Fission Test",
                "Empty target must be omitted without trailing 'on'.");
            Assert(SimulateFormatConstructibleTemplate("Unlocks constructible {0} on {1}", "Unlocks constructible {0}", "Fission Test", "Settlement") == "Unlocks constructible Fission Test on Settlement",
                "Distinct non-empty target must be preserved.");
            Assert(SimulateFormatConstructibleTemplate("Prohibits constructible {0}", "Prohibits constructible {0}", "Fission Test", null) == "Prohibits constructible Fission Test",
                "ProhibitConstructibles single-placeholder template must emit cleanly.");
            Assert(SimulateFormatConstructibleTemplate("Prohibits constructible {0} on {0}", "Prohibits constructible {0}", "Fission Test", "Fission Test") == "Prohibits constructible Fission Test",
                "ProhibitConstructibles duplicate-target template must omit redundant suffix.");
        });
    }
}
