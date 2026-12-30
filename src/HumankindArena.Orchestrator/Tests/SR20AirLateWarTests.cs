using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-20 Air &amp; Late-War semantic-fallback closure tests (from SR18_3905_semantic_fallback_audit):
/// - SF-07 [P1]: PreparationOrder.Air.SameAirMission rejects bare MP drop / secondary evidence when ObservedAirReport == null;
/// - SF-08 [P1]: FieldOperationsPanel.FormatAirUnitBreakdown emits unknown (never 0) when Units == null / UnitCount == -1;
/// - SF-10 [P1]: ZeroRenderBattleAckShim validates raw reflection types strictly without coercing null BattleOrderStatus to 0.
/// </summary>
public static class SR20AirLateWarTests
{
    private const int Width = 10, Height = 10, Seat = 1, Turn = 247;

    public static void Register(Action<string, Action> run)
    {
        run("SR20-AIR-1 (SF-07): PreparationOrder.Air.SameAirMission rejects null ObservedAirReport even with MP drop", () =>
        {
            var step = new PreparationOrder
            {
                Seat = Seat, Tool = "air_command",
                Args = new Dictionary<string, string>
                {
                    ["op"] = "air_strike", ["squadronId"] = "20235", ["units"] = "3001", ["x"] = "2", ["y"] = "0"
                }
            };
            EmpireCompleteHumanView AirView(int frame, decimal mp)
            {
                var v = new EmpireCompleteHumanView
                {
                    Meta = new TurnMetaAndVictoryState
                    {
                        EmpireIndex = Seat, Turn = Turn, SandboxFrame = frame,
                        WorldWidth = Width, WorldHeight = Height,
                        GameId = "offline-sr20-air", LoadId = "local", IsAlive = true,
                        BridgeVersion = ArenaRelease.Current, NumberOfMajorEmpires = 4,
                        FameLeaderboardEnabled = true,
                        KnownFameStandings = new List<FameStandingDto>
                        {
                            new() { EmpireIndex = Seat },
                            new() { EmpireIndex = 2 }
                        }
                    },
                    Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = Width * Height, ExploredTileCount = 4, VisibleTileCount = 4 }
                };
                v.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto { OtherEmpireIndex = 2, OtherIsAlive = true, IsAtWar = true });
                for (int i = 0; i < 4; i++)
                    v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = i, Column = i, Row = 0, VisibilityState = "LiveVisible", VisibleArmyGuid = i == 2 ? 500UL : 0UL });
                v.Military.VisibleForeignArmies.Add(new ArmyCompleteState { OwnerEmpireIndex = 2, ArmyGuid = 500UL, TileIndex = 2, Column = 2, Row = 0 });
                v.Military.OwnSquadrons.Add(new SquadronCompleteState
                {
                    SquadronGuid = 20235UL, OwnerEmpireIndex = Seat, TileIndex = 0, Column = 0, Row = 0,
                    UnitCount = 1, SquadronState = "Idle", OwnRosterVerified = true,
                    IsLockedByBattle = false, IsLockedByAirStrike = false,
                    Units = new List<UnitCompleteState>
                    {
                        new()
                        {
                            UnitGuid = 3001UL, DefinitionName = "AirUnit_Fighter",
                            OwnAbilityTags = new List<string> { "AirStrike" }, HealthRatio = 1f,
                            MovementRatio = (float)mp, MovementRatioExact = mp,
                            Operations = new UnitOperationsDto { FlightState = "Idle", StrikeRadius = 3, BombardPerTurn = 2 }
                        }
                    }
                });
                return v;
            }

            var before = AirView(800, 1m);
            var after = AirView(801, 0m);
            var (tErr, cmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("air-sf07", step.Tool, step.Args, before);
            Assert(tErr == null && cmd != null, $"Translate air_strike failed: {tErr}");
            var ticket = new GameActionResultDto
            {
                ActionId = "air-sf07", ActionType = "air_strike", Succeeded = true,
                OrderType = "OrderCreateAirStrike", OrderResponse = "Valid", PostOrderResponse = "Valid",
                OutcomeKind = OrderOutcomeKind.Applied, ObservedAirReport = null
            };
            var noReportOutcome = new ToolProcessOutcome(true, "ok", new List<(GameActionCommandDto, GameActionResultDto)> { (cmd!, ticket) }, after);
            Assert(!step.SameAirMission(before, "air-sf07", noReportOutcome),
                "SameAirMission must reject null ObservedAirReport even when aircraft MP dropped.");

            string root = FindRepoRoot();
            string prepAir = ReadRepo(root, "src/HumankindArena.Orchestrator/Scenarios/PreparationOrder.Air.cs");
            Assert(!prepAir.Contains("HasSecondaryAirStrikeEvidence", StringComparison.Ordinal) &&
                   prepAir.Contains("return ticket.ObservedAirReport != null &&", StringComparison.Ordinal),
                "PreparationOrder.Air.cs must never call HasSecondaryAirStrikeEvidence.");
        });

        run("SR20-AIR-2 (SF-08): military:air renders unknown total (never 0) when Units == null or UnitCount == -1", () =>
        {
            EmpireCompleteHumanView BaseAir() => new()
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = Seat, Turn = Turn, SandboxFrame = 810,
                    WorldWidth = Width, WorldHeight = Height,
                    GameId = "offline-sr20-sf08", LoadId = "local", IsAlive = true,
                    BridgeVersion = ArenaRelease.Current, NumberOfMajorEmpires = 4,
                    FameLeaderboardEnabled = true
                },
                Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = Width * Height }
            };

            var unkView = BaseAir();
            unkView.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 9001UL, OwnerEmpireIndex = Seat, TileIndex = 0, Column = 0, Row = 0,
                SquadronState = "Idle", UnitCount = -1, OwnRosterVerified = false, Units = null!
            });
            string unkAir = EnginePanelInspector.InspectPanel(unkView, "military", "air", null, null, null, null, highCapacity: true);
            Assert(unkAir.Contains("TotalAirUnits=unknown (ObservedPatrolling=0, unknown total)", StringComparison.Ordinal) &&
                   !unkAir.Contains("TotalAirUnits=0 (Patrolling=0, NonPatrolling=0)", StringComparison.Ordinal),
                $"SF-08 unknown squadron must emit TotalAirUnits=unknown:\n{unkAir}");

            var mixedView = BaseAir();
            mixedView.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 9002UL, OwnerEmpireIndex = Seat, TileIndex = 0, Column = 0, Row = 0,
                SquadronState = "Idle", UnitCount = 2, OwnRosterVerified = true,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 11UL, DefinitionName = "AirUnit_Fighter", IsPatrolling = true },
                    new() { UnitGuid = 12UL, DefinitionName = "AirUnit_Fighter", IsPatrolling = true }
                }
            });
            mixedView.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 9003UL, OwnerEmpireIndex = Seat, TileIndex = 1, Column = 1, Row = 0,
                SquadronState = "Idle", UnitCount = -1, OwnRosterVerified = false, Units = null!
            });
            string mixedAir = EnginePanelInspector.InspectPanel(mixedView, "military", "air", null, null, null, null, highCapacity: true);
            Assert(mixedAir.Contains("TotalAirUnits=>=2 (ObservedPatrolling=2, Observed=2 (incomplete, unknown total))", StringComparison.Ordinal),
                $"Mixed known+unknown squadrons must render >=2 with unknown total note:\n{mixedAir}");

            var nullListZero = BaseAir();
            nullListZero.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 9004UL, OwnerEmpireIndex = Seat, TileIndex = 0, Column = 0, Row = 0,
                SquadronState = "Idle", UnitCount = 0, Units = null!
            });
            string nullZeroAir = EnginePanelInspector.InspectPanel(nullListZero, "military", "air", null, null, null, null, highCapacity: true);
            Assert(nullZeroAir.Contains("Observed=0/0 (incomplete)", StringComparison.Ordinal) &&
                   !nullZeroAir.Contains("TotalAirUnits=0 (Patrolling=0, NonPatrolling=0)", StringComparison.Ordinal),
                $"Units==null with UnitCount==0 must remain incomplete:\n{nullZeroAir}");
        });

        run("SR20-AIR-3 (SF-10): ZeroRenderBattleAckShim strictly validates reflection field types without coercing null status to 0", () =>
        {
            string root = FindRepoRoot();
            string shim = ReadRepo(root, "src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.cs");
            Assert(!shim.Contains("rawStatus != null ? Convert.ToInt32(rawStatus) : 0", StringComparison.Ordinal) &&
                   !shim.Contains("_fiOrderUniqueId.GetValue(info) is ulong u ? u : 0UL", StringComparison.Ordinal) &&
                   shim.Contains("Enum.GetUnderlyingType(rawStatus.GetType())", StringComparison.Ordinal) &&
                   shim.Contains("{ CaptureDiagnostics.Unavailable(); continue; }", StringComparison.Ordinal) &&
                   shim.Contains("Convert.ToInt32(rawStatus, System.Globalization.CultureInfo.InvariantCulture)", StringComparison.Ordinal),
                "ZeroRenderBattleAckShim.cs must validate boxed reflection types strictly and call CaptureDiagnostics.Unavailable() instead of coercing null to 0.");
        });

        run("SR20-AIR-4: SR-20 touched files obey LF, zero BOM, line caps, C# 7.3, balanced delimiters, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var checks = new (string Rel, bool CheckCs73, int MaxLines)[]
            {
                ("src/HumankindArena.Orchestrator/Scenarios/PreparationOrder.Air.cs", false, 1000),
                ("src/HumankindArena.CliHost/Panels/FieldOperationsPanel.cs", false, 970),
                ("src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.cs", true, 960),
                ("src/HumankindArena.Orchestrator/Tests/SR20AirLateWarTests.cs", false, 1000)
            };
            string forbiddenPrefix = "sk-" + "st-";
            foreach (var (rel, checkCs73, maxLines) in checks)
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
                if (checkCs73)
                {
                    Assert(!Regex.IsMatch(stripped, @"\bis\s+not\b") &&
                           !Regex.IsMatch(stripped, @"\bswitch\s*\{") &&
                           !Regex.IsMatch(stripped, @"(?<![A-Za-z0-9_])new\s*\("),
                        rel + " must stay strict C# 7.3 compatible.");
                }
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
            throw new InvalidOperationException("SR20-AirLateWar assertion failed: " + message);
    }
}
