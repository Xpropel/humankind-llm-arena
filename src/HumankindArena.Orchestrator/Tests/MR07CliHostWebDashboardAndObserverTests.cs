using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-07 Gamma verification suite:
/// - WebDashboard Ranks #1, #5, #6, #10 (nullable geometry + geometryUnknown, TimelineIndexer error observability,
///   WatchLive ParseErrorCount + snippet diagnostics, RunAnalyticsSynthesizer nullable dissolved/followers/tier).
/// - OverlayHud nullable era / activity timing + fail-closed reparse diagnostic counter.
/// - CliHost MR06 P1-2, Rank #9, and MR06 P2-2 UX catches (inactive missile/air marker, native AirFields slots label,
///   completed tech raw terminal counter note, nullable Tenet/Pantheon/Treasury/LateWar guards, sidecar error counter).
/// - Observer/ScenarioBank Python ScoreError &amp; malformed-line diagnostics + manuals/06 canonical IDs &amp; line-length cap.
/// </summary>
public static class MR07CliHostWebDashboardAndObserverTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR07-Gamma-1: WebDashboard Ranks #1, #5, #6, #10 eliminate fabricated defaults and expose errors", () =>
        {
            string root = FindRepoRoot();

            string tailCore = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindArena.WebDashboard", "Telemetry", "RunTailCache.Core.cs")));
            Assert(!tailCore.Contains("\"WorldWidth\", \"worldWidth\", 76", StringComparison.Ordinal) &&
                   !tailCore.Contains("?? 76", StringComparison.Ordinal) &&
                   !tailCore.Contains("\"WorldHeight\", \"worldHeight\", 43", StringComparison.Ordinal) &&
                   !tailCore.Contains("?? 43", StringComparison.Ordinal) &&
                   !tailCore.Contains("?? true", StringComparison.Ordinal) &&
                   !tailCore.Contains("?? int.MaxValue", StringComparison.Ordinal) &&
                   tailCore.Contains("geometryUnknown", StringComparison.Ordinal) &&
                   tailCore.Contains("lastToolSucceeded = act?.LastToolSucceeded,", StringComparison.Ordinal),
                "RunTailCache.Core.cs must emit nullable map geometry with geometryUnknown, nullable lastToolSucceeded, and nullable FameRank sort.");

            string timeline = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindArena.WebDashboard", "TimelineArchiveBuilder.cs")));
            Assert(!Regex.IsMatch(timeline, @"catch\s*\{\s*\}") &&
                   timeline.Contains("IndexErrorCount", StringComparison.Ordinal) &&
                   timeline.Contains("LastIndexError", StringComparison.Ordinal) &&
                   timeline.Contains("Console.Error.WriteLine", StringComparison.Ordinal) &&
                   !timeline.Contains("ObservedValue.Count(ref reader) ?? -1", StringComparison.Ordinal),
                "TimelineArchiveBuilder.cs must remove bare catch {}, log to stderr, and expose index error counters.");

            string watchLive = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindArena.WebDashboard", "Watch", "WatchLive.cs")));
            string watchEndpoints = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindArena.WebDashboard", "Watch", "WatchEndpoints.cs")));
            Assert(watchLive.Contains("GetDiagnostics()", StringComparison.Ordinal) &&
                   watchLive.Contains("activityParseErrorCount", StringComparison.Ordinal) &&
                   watchLive.Contains("lastActivityParseErrorSnippet", StringComparison.Ordinal) &&
                   watchLive.Contains("Console.Error.WriteLine", StringComparison.Ordinal) &&
                   !watchLive.Contains("obj.Int(\"Turn\")??-1", StringComparison.Ordinal) &&
                   !watchLive.Contains("g.Int(\"NumberOfMajorEmpires\")??0", StringComparison.Ordinal) &&
                   watchEndpoints.Contains("diagnostics=svc.GetDiagnostics()", StringComparison.Ordinal),
                "WatchLive.cs + WatchEndpoints.cs must expose ParseErrorCount/snippet diagnostics and remove ?? -1/?? 0 coalesces.");

            string synth = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindArena.WebDashboard", "Analytics", "RunAnalyticsSynthesizer.cs")));
            Assert(synth.Contains("r != null && r.FollowersCount is 0 && peakFollowers is > 0", StringComparison.Ordinal) &&
                   !synth.Contains("r?.FollowersCount ?? 0", StringComparison.Ordinal) &&
                   !synth.Contains("r?.HolySitesCount ?? 0", StringComparison.Ordinal) &&
                   !synth.Contains("r?.Tier ?? -1", StringComparison.Ordinal),
                "RunAnalyticsSynthesizer.cs must keep followers/holySites/tier nullable and never mark null followers dissolved.");

            string programCs = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindArena.WebDashboard", "Program.cs")));
            Assert(programCs.Contains("Results.BadRequest", StringComparison.Ordinal) &&
                   !programCs.Contains("empireIndex ?? 0", StringComparison.Ordinal) &&
                   !programCs.Contains("afterTurn ?? 0", StringComparison.Ordinal),
                "WebDashboard Program.cs must validate afterTurn and empireIndex instead of defaulting to 0.");
        });

        run("MR07-Gamma-2: OverlayHud preserves nullable era/timing and tracks fail-closed reparse errors", () =>
        {
            string root = FindRepoRoot();
            string inspector = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindArena.OverlayHud", "EmpireInspectorService.cs")));
            string tailers = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindArena.OverlayHud", "LiveArenaStateTracker.LogTailers.cs")));
            string tracker = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindArena.OverlayHud", "LiveArenaStateTracker.cs")));
            Assert(inspector.Contains("EraIndex;", StringComparison.Ordinal) &&
                   inspector.Contains("Era unknown", StringComparison.Ordinal) &&
                   !inspector.Contains("?.EraIndex ?? 0", StringComparison.Ordinal) &&
                   inspector.Contains("InspectorErrorCount", StringComparison.Ordinal),
                "EmpireInspectorService.cs must render unknown era on null and track error counters.");
            Assert(tailers.Contains("SecurityCheckErrorCount", StringComparison.Ordinal) &&
                   tailers.Contains("return true;", StringComparison.Ordinal),
                "LiveArenaStateTracker.LogTailers.cs must keep IsReparsePointPath fail-closed and count errors.");
            Assert(!tracker.Contains("call?.Turn ?? 0", StringComparison.Ordinal) &&
                   !tracker.Contains("call?.TotalElapsedMs ?? 0", StringComparison.Ordinal) &&
                   tracker.Contains("TrackerErrorCount", StringComparison.Ordinal),
                "LiveArenaStateTracker.cs must preserve nullable turn/latency and expose tracker error counter.");
        });

        run("MR07-Gamma-3: CliHost MR06 P2-2 marks inactive silo, clarifies AirFields header, and labels completed tech counters", () =>
        {
            var view = BuildBaseView();
            view.Meta.WorldWidth = 100;
            view.Meta.WorldHeight = 50;
            view.Map.TotalWorldTiles = 5000;
            int siloA = 9 * 100 + 69;
            int siloB = 9 * 100 + 72;
            view.Military.MissileSiloTileIndices.Add(siloA);
            view.Military.MissileSiloTileIndices.Add(siloB);
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 9001UL,
                Name = "Carthage",
                Status = "City",
                UnitSpawnSlots = new List<UnitSpawnSlotDto>
                {
                    new() { UnitSpawnType = "Missile", TileIndex = siloA, HasSpawnPoint = true }
                },
                Districts = new List<DistrictCompleteState>
                {
                    new() { DistrictGuid = 11UL, DefinitionName = "Extension_Base_MissileSilo", TileIndex = siloA, Status = "Normal" },
                    new() { DistrictGuid = 12UL, DefinitionName = "Extension_Base_MissileSilo", TileIndex = siloB, Status = "Normal" },
                    new() { DistrictGuid = 13UL, DefinitionName = "Extension_Base_Airport", TileIndex = 19 * 100 + 66, Status = "Normal" }
                }
            });

            string airPanel = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(airPanel.Contains("(69,9) [active]", StringComparison.Ordinal) &&
                   airPanel.Contains("(72,9) [inactive]", StringComparison.Ordinal) &&
                   airPanel.Contains("AirportSpawnSites (0)", StringComparison.Ordinal) &&
                   airPanel.Contains("native AirFields", StringComparison.Ordinal),
                $"military:air must tag active/inactive silos and clarify native AirFields slots:\n{airPanel}");

            var tree = new AllTechnologiesSnapshotDto
            {
                GameId = view.Meta.GameId,
                LoadId = view.Meta.LoadId,
                Turn = view.Meta.Turn,
                EmpireIndex = view.Meta.EmpireIndex,
                SandboxFrame = view.Meta.SandboxFrame,
                Technologies = new List<TechnologyTreeNodeDto>
                {
                    new()
                    {
                        DefinitionName = "Technology_Era1_Carpentry",
                        State = "Completed",
                        EraIndex = 1,
                        IndexInQueue = -1,
                        ResearchCostExact = 0m,
                        ResearchInvestedInPercentExact = 1m,
                        ResearchGainInPercentExact = 0m,
                        RemainingTurns = 0
                    }
                }
            };
            string treeText = EnginePanelInspector.FormatTechTreePanel(view, tree, "tech-tree.json");
            Assert(treeText.Contains("raw native terminal counters", StringComparison.Ordinal) &&
                   treeText.Contains("(raw terminal)", StringComparison.Ordinal) &&
                   treeText.Contains("Cost=0 | Invested=100% | Gain=0%", StringComparison.Ordinal) &&
                   !treeText.Contains("Invested=1%", StringComparison.Ordinal),
                $"ResearchTreePanel must explain completed techs retain raw native terminal counters:\n{treeText}");

            view.Technology.AvailableCount = null;
            view.Technology.AllTechnologies = new List<TechnologyNodeDto>();
            string offlineText = EnginePanelInspector.FormatOfflineTechTreeFallback(view);
            Assert(offlineText.Contains("Available=unknown | Locked=unknown", StringComparison.Ordinal),
                $"Offline tech tree fallback must report unknown instead of -1 when counts are null:\n{offlineText}");

            string tempDir = Path.Combine(Path.GetTempPath(), "mr07_sidecar_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                int beforeErr = EnginePanelInspector.OfflineSidecarLoadErrorCount;
                File.WriteAllText(Path.Combine(tempDir, "tech-tree.json"), "{ invalid json", Encoding.UTF8);
                bool loaded = EnginePanelInspector.TryLoadOfflineSidecar<AllTechnologiesSnapshotDto>(tempDir, "tech-tree.json", out _, out _);
                Assert(!loaded && EnginePanelInspector.OfflineSidecarLoadErrorCount > beforeErr &&
                       !string.IsNullOrEmpty(EnginePanelInspector.LastOfflineSidecarLoadError),
                    "TryLoadOfflineSidecar must increment OfflineSidecarLoadErrorCount on malformed JSON.");
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch (IOException) { }
            }
        });

        run("MR07-Gamma-4: CliHost Rank #9 and P1-2 fail closed on null threshold, tenet, treasury deficit, and late-war GUIDs", () =>
        {
            var view = BuildBaseView();
            view.Meta.BridgeVersion = "0.6.15";
            view.Religion.CanCreateFirstReligion = null;
            view.Religion.FirstReligionPopulationThreshold = null;
            view.Economy.TotalPopulationAndUnitsExact = 20m;
            Assert(!ActionAvailabilityEvaluator.CanFoundPantheon(view),
                "CanFoundPantheon must not assume threshold=10 when FirstReligionPopulationThreshold is null.");

            Assert(ActionAvailabilityEvaluator.ResolveTenetTierRemainingTenetsExact(view.Religion, 2) == null &&
                   ActionAvailabilityEvaluator.ResolveTenetTierRemainingTenets(view.Religion, 2) == -1,
                "ResolveTenetTierRemainingTenetsExact must return null on missing tier while legacy wrapper preserves -1.");

            view.Economy.MoneyStockExact = -50m;
            view.Economy.MoneyNetExact = -5m;
            view.Economy.ConsecutiveTurnsInMoneyDeficit = null;
            string treasury = TreasuryReading.Explain(view);
            Assert(!treasury.Contains("BANKRUPT", StringComparison.Ordinal) &&
                   treasury.Contains("deficit streak unknown", StringComparison.Ordinal) &&
                   treasury.Contains("ConsecutiveBankruptTurns=unknown", StringComparison.Ordinal),
                $"TreasuryReading.Explain must not fabricate 0 deficit turns on null:\n{treasury}");

            string root = FindRepoRoot();
            string lateWar = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "LateWarTelemetryPanels.cs")));
            Assert(!lateWar.Contains("stealth.ArmyGuid ?? 0UL", StringComparison.Ordinal) &&
                   !lateWar.Contains("surv.SettlementGuid ?? 0UL", StringComparison.Ordinal) &&
                   lateWar.Contains("armyId=unknown", StringComparison.Ordinal),
                "LateWarTelemetryPanels.cs must not coalesce null ArmyGuid/SettlementGuid to 0UL.");

            string selfTest = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "CliSelfTestCommand.cs")));
            Assert(!selfTest.Contains("ExpectedTurn.GetValueOrDefault()", StringComparison.Ordinal) &&
                   selfTest.Contains("roundTripped.ExpectedTurn != 68", StringComparison.Ordinal),
                "CliSelfTestCommand.cs must compare nullable ExpectedTurn != 68 directly.");
        });

        run("MR07-Gamma-5: Observer/ScenarioBank Python diagnostics and manuals/06 canonical IDs + line-length cap", () =>
        {
            string root = FindRepoRoot();
            string readback = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "ReadbackPort.Trials.cs"));
            string caseRec = File.ReadAllText(Path.Combine(root, "tools", "Observer", "Src", "CaseRecordingPort.cs"));
            string recWatch = File.ReadAllText(Path.Combine(root, "tools", "Observer", "Src", "RecordWatchLibrary.cs"));
            Assert(readback.Contains("ScoreError", StringComparison.Ordinal) &&
                   !readback.Contains("catch { }", StringComparison.Ordinal),
                "ReadbackPort.Trials.cs must record ScoreError instead of silent pass.");
            Assert(caseRec.Contains("Observation unavailable", StringComparison.Ordinal) &&
                   caseRec.Contains("Recorded without an action list", StringComparison.Ordinal) &&
                   caseRec.Contains("skipped_markers", StringComparison.Ordinal),
                "CaseRecordingPort.cs must surface exception types and skipped marker counts.");
            Assert(recWatch.Contains("SkippedMalformedToolLogLines", StringComparison.Ordinal) &&
                   recWatch.Contains("Manifest[\"TotalLlmCalls\"] = null", StringComparison.Ordinal),
                "RecordWatchLibrary.cs must count malformed tool log lines and preserve nullable TotalLlmCalls.");

            string manualsDir = Path.Combine(root, "manuals");
            string[] files = Directory.GetFiles(manualsDir, "0*.md").OrderBy(p => p, StringComparer.Ordinal).ToArray();
            Assert(files.Length == 7, $"Expected 7 manuals (00..06), found {files.Length}.");
            foreach (string path in files)
            {
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                int maxLen = lines.Length > 0 ? lines.Max(l => l.Length) : 0;
                Assert(maxLen <= 807, $"{Path.GetFileName(path)} max line length {maxLen} exceeds 807-char cap.");
            }
            string m06 = File.ReadAllText(Path.Combine(manualsDir, "06_action_tools_and_protocol_reference.md"), Encoding.UTF8);
            Assert(m06.Contains("canonical ID required, not `\"06\"`", StringComparison.Ordinal) &&
                   m06.Contains("optional end-to-end", StringComparison.Ordinal) &&
                   m06.Contains("MR-06b", StringComparison.Ordinal),
                "manuals/06 must document canonical read_manual.topic IDs and end-to-end optional army_cursor_* defaults.");
        });
    }

    private static EmpireCompleteHumanView BuildBaseView() => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            GameId = "mr07-game",
            LoadId = "mr07-load",
            Turn = 120,
            EmpireIndex = 0,
            SandboxFrame = 42,
            NumberOfMajorEmpires = 2,
            BridgeVersion = "0.6.20"
        },
        Map = new MapVisionState(),
        Economy = new EconomyAndResourcesState(),
        EraAndCulture = new EraAndCultureState(),
        Religion = new ReligionCompleteState(),
        Technology = new TechnologyCompleteState(),
        Military = new MilitaryCompleteState(),
        Settlements = new List<SettlementCompleteState>(),
        Diplomacy = new DiplomacyCompleteState()
    };

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static string StripCSharpComments(string src) =>
        Regex.Replace(src, @"//[^\r\n]*|/\*[\s\S]*?\*/", string.Empty);

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR07 assertion failed: " + message);
    }
}
