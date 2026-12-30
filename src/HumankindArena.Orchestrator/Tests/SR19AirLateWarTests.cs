using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-19 Air &amp; Late-War follow-up tests:
/// - Ensures LateWarTelemetryPanels.Compact.cs (military:patrols) and AirPatrolCoverageHelper (military:air)
///   share identical own-covered/uncovered counts by excluding 0UL and SR-08 explicitly inactive own units;
/// - Pins SR-18 IL S1/S3/S4 air-strike lifecycle, dogfight loss, and AA-assist honesty contracts;
/// - Verifies LF, zero BOM, balanced delimiters, line caps, and strict purity across touched files.
/// </summary>
public static class SR19AirLateWarTests
{
    private const int Width = 20, Height = 10, Seat = 0, Turn = 357, Frame = 710;

    public static void Register(Action<string, Action> run)
    {
        run("SR19-AIR-1: Compact grouped patrols and military:air agree 100% when 0UL or SR-08 inactive own unit appears", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = Seat, Turn = Turn, SandboxFrame = Frame,
                    WorldWidth = Width, WorldHeight = Height,
                    GameId = "offline-sr19-air", LoadId = "local", IsAlive = true,
                    BridgeVersion = ArenaRelease.Current, NumberOfMajorEmpires = 4,
                    FameLeaderboardEnabled = true
                },
                Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = Width * Height }
            };
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 100UL, Name = "CapZero", Status = "City", MainTerritoryIndex = 0 });
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 101UL, Name = "CapOne", Status = "City", MainTerritoryIndex = 1 });
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 102UL, Name = "CapTwo", Status = "City", MainTerritoryIndex = 2 });
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 103UL, Name = "CapThree", Status = "City", MainTerritoryIndex = 3 });
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 600UL, OwnerEmpireIndex = Seat, Column = 2, Row = 1, TileIndex = Width + 2,
                TerritoryIndex = 2, SquadronState = "Idle", UnitCount = 2, OwnRosterVerified = true,
                Units = new List<UnitCompleteState>
                {
                    new()
                    {
                        UnitGuid = 501UL, DefinitionName = "AirUnit_Fighter", IsPatrolling = false,
                        Operations = new UnitOperationsDto { FlightState = "Idle" }
                    },
                    new()
                    {
                        UnitGuid = 502UL, DefinitionName = "AirUnit_Fighter", IsPatrolling = true,
                        Operations = new UnitOperationsDto { FlightState = "Patrolling" }
                    }
                }
            });
            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = Seat, Turn = Turn, SandboxFrame = Frame,
                TerritoryAirPatrols = new List<TerritoryAirPatrolDto>
                {
                    new() { TerritoryIndex = 0, OwnPatrollingUnitGuids = new List<ulong> { 0UL }, ForeignPatrollingUnitCount = 0, PatrollingUnitCount = 1 },
                    new() { TerritoryIndex = 1, OwnPatrollingUnitGuids = new List<ulong> { 501UL }, ForeignPatrollingUnitCount = 0, PatrollingUnitCount = 1 },
                    new() { TerritoryIndex = 2, OwnPatrollingUnitGuids = new List<ulong> { 502UL }, ForeignPatrollingUnitCount = 0, PatrollingUnitCount = 1 },
                    new() { TerritoryIndex = 3, OwnPatrollingUnitGuids = new List<ulong> { 502UL }, ForeignPatrollingUnitCount = 0, PatrollingUnitCount = 1 }
                }
            };

            var sbPatrols = new StringBuilder();
            LateWarTelemetryPanels.AppendAirPatrolsAndInfrastructure(sbPatrols, view.LateWarTelemetry, view, PromptBudgetPolicy.HighCapacity1M70);
            string patrolsText = sbPatrols.ToString();
            Assert(patrolsText.Contains("4 patrolled territories (2 own-covered by 1 own units", StringComparison.Ordinal) &&
                   patrolsText.Contains("unitId=502 ", StringComparison.Ordinal) &&
                   !patrolsText.Contains("unitId=501 ", StringComparison.Ordinal) &&
                   patrolsText.Contains("Terr#0 (Own: CapZero)", StringComparison.Ordinal) &&
                   patrolsText.Contains("Terr#1 (Own: CapOne)", StringComparison.Ordinal) &&
                   !patrolsText.Contains("Terr#2 (Own:", StringComparison.Ordinal) &&
                   !patrolsText.Contains("Terr#3 (Own:", StringComparison.Ordinal),
                $"Grouped patrols must exclude 0UL and SR-08 inactive unit 501:\n{patrolsText}");

            string airText = EnginePanelInspector.InspectPanel(view, "military", "air", null, null, null, null, highCapacity: true);
            Assert(airText.Contains("Air patrol coverage: 4 patrolled territories (2 own-covered); 2 uncovered own/contested", StringComparison.Ordinal),
                $"military:air must match grouped patrols (4/2/2):\n{airText}");
        });

        run("SR19-AIR-2: SR-18 IL S1/S3/S4 air-strike lifecycle, dogfight loss, and AA-assist honesty pins", () =>
        {
            string root = FindRepoRoot();
            string reportOrders = ReadRepo(root, "src/HumankindLLMBridge/Orders/PlayerReportOrders.cs");
            string ownReports = ReadRepo(root, "src/HumankindLLMBridge/Extractors/OwnStrikeReports.cs");
            string deathObs = ReadRepo(root, "src/HumankindLLMBridge/Orders/OwnBattleDeathObserver.cs");
            string liveStrike = ReadRepo(root, "src/HumankindArena.Orchestrator/Tools/LiveStrikePanel.cs");
            string strikeGuard = ReadRepo(root, "src/PlayerScope/BridgeGuard/StrikePreviewGuard.cs");
            string compact = ReadRepo(root, "src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.Compact.cs");

            Assert(reportOrders.Contains("phase!=\"Start\" && phase!=\"ResultAcknowledge\"", StringComparison.Ordinal),
                "PlayerReportOrders.cs must match AirStrikeState.Start (1) and ResultAcknowledge (9).");
            Assert(ownReports.Contains("report.WasInDogfight=source.EmpireIndex==me ? (bool?)source.WasInDogfight : null;", StringComparison.Ordinal) &&
                   ownReports.Contains("StrikerDeadAirUnitsFromDogfightCount", StringComparison.Ordinal) &&
                   ownReports.Contains("TargetDeadAirUnitsFromDogFightCount", StringComparison.Ordinal),
                "OwnStrikeReports.cs must preserve dogfight state and shot-down air loss counters.");
            Assert(deathObs.Contains("BattleReportActionTypes.AirStrike", StringComparison.Ordinal) &&
                   deathObs.Contains("BattleReportActionTypes.MissileStrike", StringComparison.Ordinal) &&
                   deathObs.Contains("BattleReportActionTypes.NuclearStrike", StringComparison.Ordinal),
                "OwnBattleDeathObserver.cs must preserve battle report action types 36/37/nuclear.");
            Assert(liveStrike.Contains("Interception unknown.", StringComparison.Ordinal) &&
                   !liveStrike.Contains("/ 100", StringComparison.Ordinal) &&
                   !liveStrike.Contains("/100", StringComparison.Ordinal) &&
                   strikeGuard.Contains("p.AntiAirDefenderCombatStrength!=null", StringComparison.Ordinal) &&
                   strikeGuard.Contains("p.AntiAirSources.Count!=0", StringComparison.Ordinal),
                "LiveStrikePanel and StrikePreviewGuard must never recompute /100 AA damage or leak private AA totals.");
            Assert(compact.Contains("AirPatrolCoverageHelper.BuildOwnExplicitlyInactiveUnitGuids", StringComparison.Ordinal) &&
                   compact.Contains("if (hasValidOwnUnit && terrIdx is int ti && ti >= 0) ownCoveredTerrs.Add(ti);", StringComparison.Ordinal),
                "LateWarTelemetryPanels.Compact.cs must reuse BuildOwnExplicitlyInactiveUnitGuids and gate ownCoveredTerrs on hasValidOwnUnit.");
        });

        run("SR19-AIR-3: Touched SR-19 files obey pure LF, zero BOM, line caps, balanced delimiters, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var checks = new (string Rel, int MaxLines)[]
            {
                ("src/HumankindArena.CliHost/Panels/AirPatrolCoverageHelper.cs", 1000),
                ("src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.Compact.cs", 980),
                ("src/HumankindArena.Orchestrator/Tests/SR19AirLateWarTests.cs", 1000)
            };
            string forbiddenPrefix = "sk-" + "st-";
            foreach (var (rel, maxLines) in checks)
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), rel + " must not have UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), rel + " must use pure LF.");
                string raw = Encoding.UTF8.GetString(bytes);
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= maxLines, $"{rel} has {lines} lines (>{maxLines}).");
                string stripped = StripCommentsAndStrings(raw);
                Assert(CountChars(stripped, '{', '}') == 0 && CountChars(stripped, '(', ')') == 0 && CountChars(stripped, '[', ']') == 0,
                    rel + " has unbalanced delimiters.");
                Assert(!Regex.IsMatch(stripped, @"catch\s*\{\s*\}") &&
                       !Regex.IsMatch(stripped, @"\?\?\s*0\b") &&
                       !raw.Contains("must" + "Purge", StringComparison.Ordinal) &&
                       !raw.Contains(forbiddenPrefix, StringComparison.Ordinal) &&
                       !Regex.IsMatch(stripped, @"\.GetValueOrDefault\s*\(\s*\)"),
                    rel + " violates strict hygiene gate.");
            }
        });
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8);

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

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static int CountChars(string code, char open, char close)
    {
        int depth = 0;
        foreach (char c in code)
        {
            if (c == open) depth++;
            else if (c == close) depth--;
        }
        return depth;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR19-AirLateWar assertion failed: " + message);
    }
}
