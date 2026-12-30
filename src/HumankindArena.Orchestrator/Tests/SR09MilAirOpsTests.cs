using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-09 Military Air &amp; Operations audit tests (T147 4-turn war-to-recovery + OwnStrikeReport /
/// NuclearStrikeDto / ActiveRansackDto):
/// - SR-07 main_T420 had 0 air_strike/missile_strike/nuclear_strike/artillery_strike orders (genuine non-trigger),
///   while CompletedRansacks fired live 29 times; verifies extractor L1/FoW invariants and FieldIdentity gates.
/// </summary>
public static class SR09MilAirOpsTests
{
    private const int Seat = 0, Turn = 147, Width = 20, Height = 10;

    public static void Register(Action<string, Action> run)
    {
        run("SR09-MAO-1: OwnStrikeReports L1/FoW invariants and FieldIdentity.SafeReport behavioral gates", () =>
        {
            var initiatorOk = new OwnStrikeReport
            {
                Viewer = Seat, TileIndex = 25, Action = "AirStrike", AsInitiator = true,
                OwnFormation = 500UL, OwnUnitIds = new List<ulong> { 501UL, 502UL }, OwnAirLosses = 1,
                OwnWarSupportGainExact = 4m, OwnWarSupportGain = 4f
            };
            Assert(FieldIdentity.SafeReport(initiatorOk, Seat), "Valid initiator OwnStrikeReport must pass SafeReport.");

            var targetOk = new OwnStrikeReport
            {
                Viewer = Seat, TileIndex = 25, Action = "NuclearStrike", AsInitiator = false,
                OwnAirLosses = 0, OwnLandLosses = 2, OwnNavalLosses = 1, OwnDistrictLosses = 3
            };
            Assert(FieldIdentity.SafeReport(targetOk, Seat), "Valid target OwnStrikeReport must pass SafeReport.");

            Assert(!FieldIdentity.SafeReport(initiatorOk, Seat + 1), "Foreign viewer must fail SafeReport.");

            var dupUnits = new OwnStrikeReport
            {
                Viewer = Seat, TileIndex = 25, Action = "AirStrike", AsInitiator = true,
                OwnFormation = 500UL, OwnUnitIds = new List<ulong> { 501UL, 501UL }, OwnAirLosses = 0
            };
            Assert(!FieldIdentity.SafeReport(dupUnits, Seat), "Duplicate OwnUnitIds must fail SafeReport.");

            var orphanUnits = new OwnStrikeReport
            {
                Viewer = Seat, TileIndex = 25, Action = "AirStrike", AsInitiator = true,
                OwnFormation = 0UL, OwnUnitIds = new List<ulong> { 501UL }, OwnAirLosses = 0
            };
            Assert(!FieldIdentity.SafeReport(orphanUnits, Seat), "OwnUnitIds without OwnFormation must fail SafeReport.");

            var noneAction = new OwnStrikeReport
            {
                Viewer = Seat, TileIndex = 25, Action = "None", AsInitiator = true, OwnAirLosses = 0
            };
            Assert(!FieldIdentity.SafeReport(noneAction, Seat), "Action=None must fail SafeReport.");

            var missingTargetLoss = new OwnStrikeReport
            {
                Viewer = Seat, TileIndex = 25, Action = "ArtilleryStrike", AsInitiator = false,
                OwnAirLosses = 0, OwnLandLosses = null, OwnNavalLosses = 0, OwnDistrictLosses = 0
            };
            Assert(!FieldIdentity.SafeReport(missingTargetLoss, Seat), "Target row with null OwnLandLosses must fail SafeReport.");

            string root = FindRepoRoot();
            string src = ReadRepo(root, "src/HumankindLLMBridge/Extractors/OwnStrikeReports.cs");
            string reportOrders = ReadRepo(root, "src/HumankindLLMBridge/Orders/PlayerReportOrders.cs");
            Assert(src.Contains("ReadPendingReports(me,game.Turn)", StringComparison.Ordinal) &&
                   src.Contains("HasSelfTargetDamage(mine, me, strikerColGuid)", StringComparison.Ordinal) &&
                   src.Contains("decimal targetOnlyWs = totalWs.Value - strikerWs.Value;", StringComparison.Ordinal) &&
                   src.Contains("if (FieldIdentity.SafeReport(report,me))", StringComparison.Ordinal) &&
                   src.Contains("!entry.Row.TileIndex.HasValue", StringComparison.Ordinal),
                "OwnStrikeReports.cs must preserve self-target WS delta, TileIndex FoW gate, and SafeReport checks.");
            Assert(reportOrders.IndexOf("PublishedReports(seat)", StringComparison.Ordinal) <
                   reportOrders.IndexOf("if (!RequiresAnimationReceipt(seat))return rows;", StringComparison.Ordinal),
                "PlayerReportOrders.ReadPendingReports must emit PublishedReports before RequiresAnimationReceipt ZeroRender gate.");
        });

        run("SR09-MAO-2: NuclearStrikeDto / ActiveRansackDto L1 pins and OwnRansackResult war-recovery behavioral gates", () =>
        {
            var view = BuildWarRecoveryView();
            var okRansack = new ActiveRansackDto
            {
                ArmyGuid = 700UL, ArmyEmpireIndex = Seat, TileIndex = 25, Column = 5, Row = 1,
                TargetType = "District", DistrictDefinitionName = "Extension_Base_Science", IsAdministrativeCenter = true,
                TurnCompleted = Turn, InitialDuration = 3, RemainingTurns = 0, MoneyRewardReceivedExact = 40m
            };
            Assert(FieldIdentity.OwnRansackResult(view, okRansack), "Valid completed own ransack must pass OwnRansackResult.");

            var foreignRansack = new ActiveRansackDto
            {
                ArmyGuid = 700UL, ArmyEmpireIndex = 1, TileIndex = 25, Column = 5, Row = 1,
                TargetType = "District", TurnCompleted = Turn, InitialDuration = 3, RemainingTurns = 0
            };
            Assert(!FieldIdentity.OwnRansackResult(view, foreignRansack), "Foreign completed ransack must fail OwnRansackResult.");

            var liveTargetRansack = new ActiveRansackDto
            {
                ArmyGuid = 700UL, ArmyEmpireIndex = Seat, TargetEmpireIndex = 1, TileIndex = 25, Column = 5, Row = 1,
                TargetType = "District", TurnCompleted = Turn, InitialDuration = 3, RemainingTurns = 0
            };
            Assert(!FieldIdentity.OwnRansackResult(view, liveTargetRansack), "Completed ransack exposing TargetEmpireIndex must fail OwnRansackResult.");

            var foggedRansack = new ActiveRansackDto
            {
                ArmyGuid = 700UL, ArmyEmpireIndex = Seat, TileIndex = 26, Column = 6, Row = 1,
                TargetType = "District", TurnCompleted = Turn, InitialDuration = 3, RemainingTurns = 0
            };
            Assert(!FieldIdentity.OwnRansackResult(view, foggedRansack), "Completed ransack on fogged tile must fail OwnRansackResult.");

            var futureRansack = new ActiveRansackDto
            {
                ArmyGuid = 700UL, ArmyEmpireIndex = Seat, TileIndex = 25, Column = 5, Row = 1,
                TargetType = "District", TurnCompleted = Turn + 1, InitialDuration = 3, RemainingTurns = 0
            };
            Assert(!FieldIdentity.OwnRansackResult(view, futureRansack), "Future-turn completed ransack must fail OwnRansackResult.");

            string root = FindRepoRoot();
            string milExt = ReadRepo(root, "src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.cs");
            string combatProps = ReadRepo(root, "src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.CombatProps.cs");
            Assert(milExt.Contains("NuclearStrikeInfo", StringComparison.Ordinal) &&
                   milExt.Contains("TryGetAirStrike", StringComparison.Ordinal) &&
                   milExt.Contains("NuclearStrikeCanceled", StringComparison.Ordinal) &&
                   milExt.Contains("return; // A stable live pool supersedes all presentation rows.", StringComparison.Ordinal),
                "MilitaryAndCombatExtractor.cs must keep L1 NuclearStrikeInfo primary and AirStrike.NuclearStrikeCanceled lookup.");
            Assert(combatProps.Contains("if (!liveRansacks && uiGameData", StringComparison.Ordinal) &&
                   combatProps.Contains("else if (!liveInfiltrations && uiGameData", StringComparison.Ordinal) &&
                   combatProps.Contains("mil.CompletedRansacks.Add", StringComparison.Ordinal) &&
                   !combatProps.Contains("dto.MoneyRewardReceivedExact =", StringComparison.Ordinal) &&
                   combatProps.Contains("IsAdministrativeCenter=rk.IsAdministrativeCenter", StringComparison.Ordinal),
                "CombatProps.cs must keep FieldHandoff19 and completed ransack metadata invariants.");
        });

        run("SR09-MAO-3: Audited and created SR-09 files obey preserved EOL, zero BOM, line caps, C# 7.3, and strict hygiene", () =>
        {
            string root = FindRepoRoot();
            var checks = new (string Rel, bool CheckCs73, bool AllowCrlf, int MaxLines)[]
            {
                ("src/HumankindLLMBridge/Extractors/OwnStrikeReports.cs", true, false, 1000),
                ("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.CombatProps.cs", true, false, 1000),
                ("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs", true, false, 800),
                ("src/HumankindLLMBridge/Extractors/StateExtractorCore.cs", true, true, 970),
                ("src/HumankindArena.Orchestrator/Tests/SR09MilAirOpsTests.cs", false, false, 1000)
            };
            foreach (var (rel, checkCs73, allowCrlf, maxLines) in checks)
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF), rel + " must not have UTF-8 BOM.");
                if (!allowCrlf) Assert(!bytes.Contains((byte)'\r'), rel + " must use pure LF.");
                string raw = Encoding.UTF8.GetString(bytes);
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= maxLines, $"{rel} has {lines} lines (>{maxLines}).");
                string stripped = StripCommentsAndStrings(raw);
                Assert(CountBraces(stripped) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(stripped, @"catch\s*\{\s*\}"), rel + " must not contain empty catch blocks.");
                Assert(!Regex.IsMatch(stripped, @"\?\?\s*0\b") &&
                       !raw.Contains("must" + "Purge", StringComparison.Ordinal) &&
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

        run("SR09-MAO-4: SR-08 Attempt 2 mid-flight air-strike regression (Squadron 31543 / [29431,30006] Idle + 2 OwnStrikeReports)", () =>
        {
            const int seat = 1, turn = 297, frame = 796, width = 80, height = 40;
            int targetTile = 9 * width + 74;
            string reportId = "BB49DFC5AB80" + new string('0', 52);
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = seat, Turn = turn, SandboxFrame = frame,
                    WorldWidth = width, WorldHeight = height,
                    GameId = "offline-sr09-t297", LoadId = "local", IsAlive = true,
                    BridgeVersion = ArenaRelease.Current, NumberOfMajorEmpires = 4,
                    FameLeaderboardEnabled = true
                },
                Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = width * height, ExploredTileCount = 1, VisibleTileCount = 1 },
                LateWarTelemetry = new LateWarTelemetryDto { ViewerEmpireIndex = seat, Turn = turn, SandboxFrame = frame, TerritoryAirPatrols = new List<TerritoryAirPatrolDto>() }
            };
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 15, OwnerEmpireIndex = seat, Claimed = true, TotalTileCount = 1,
                AdminCenterTileIndex = targetTile, SettlementCenterTileIndex = targetTile
            });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = targetTile, Column = targetTile % width, Row = targetTile / width,
                TerritoryIndex = 15, VisibilityState = "LiveVisible", VisibleSquadronGuid = 31543UL
            });
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 31543UL, OwnerEmpireIndex = seat, TileIndex = targetTile, TerritoryIndex = 15,
                UnitCount = 2, SquadronState = "Idle",
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 29431UL, DefinitionName = "AirUnit_Fighter", IsPatrolling = false, Operations = new UnitOperationsDto { FlightState = "Idle" } },
                    new() { UnitGuid = 30006UL, DefinitionName = "AirUnit_Fighter", IsPatrolling = false, Operations = new UnitOperationsDto { FlightState = "Idle" } }
                }
            });
            view.Military.ReportAcknowledgements.Add(new PendingReportAck
            {
                ReportId = reportId, Viewer = seat, Turn = turn, TileIndex = targetTile,
                Action = "ack_bombardment", Phase = "AirStrike", OwnParticipationVerified = true
            });
            view.Military.OwnStrikeReports.Add(new OwnStrikeReport
            {
                SourceReportId = reportId, Viewer = seat, TileIndex = targetTile,
                Action = "AirStrike", AsInitiator = true, OwnFormation = 31543UL,
                OwnUnitIds = new List<ulong> { 29431UL, 30006UL }, OwnAirLosses = 0,
                OwnWarSupportGainExact = 2m, OwnWarSupportGain = 2f
            });
            view.Military.OwnStrikeReports.Add(new OwnStrikeReport
            {
                SourceReportId = reportId, Viewer = seat, TileIndex = targetTile,
                Action = "AirStrike", AsInitiator = false, OwnAirLosses = 0,
                OwnLandLosses = 0, OwnNavalLosses = 0, OwnDistrictLosses = 0,
                OwnHealthLostExact = 0.171m
            });
            foreach (var r in view.Military.OwnStrikeReports)
                Assert(FieldIdentity.SafeReport(r, seat), "SR-08 Attempt 2 OwnStrikeReport row must pass SafeReport.");

            // Clean post-fix state: lagging units excluded from TerritoryAirPatrols -> PlayerViewBoundary & LateMapVisibility pass.
            Assert(LateMapVisibility.Scoped(view), "Mid-flight air-strike view with excluded stale patrols must pass LateMapVisibility.Scoped.");
            PlayerViewBoundary.Check(view, seat, "offline-sr09-t297", turn);

            // Reproduce pre-fix failure: stale lagging Territory.PatrollingUnits entries [29431, 30006] are rejected.
            view.LateWarTelemetry.TerritoryAirPatrols.Add(new TerritoryAirPatrolDto
            {
                TerritoryIndex = 15, OwnPatrollingUnitGuids = new List<ulong> { 29431UL, 30006UL },
                ForeignPatrollingUnitCount = 0, PatrollingUnitCount = 2
            });
            Assert(!LateMapVisibility.Scoped(view), "Stale non-patrolling units in TerritoryAirPatrols must fail LateMapVisibility.Scoped.");
            bool threw = false;
            try { PlayerViewBoundary.Check(view, seat, "offline-sr09-t297", turn); }
            catch (InvalidDataException) { threw = true; }
            Assert(threw, "Stale non-patrolling units in TerritoryAirPatrols must trip PlayerViewBoundary.Check.");

            string root = FindRepoRoot();
            string lateWar = ReadRepo(root, "src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs");
            string stateCore = ReadRepo(root, "src/HumankindLLMBridge/Extractors/StateExtractorCore.cs");
            Assert(lateWar.Contains("FiDodPatrollingStatus = Field(DeptDefenseType, \"PatrollingStatus\")", StringComparison.Ordinal) &&
                   lateWar.Contains("BuildLiveUnitPatrolMap(uiGameData)", StringComparison.Ordinal) &&
                   lateWar.Contains("ownActivePatrols == null || ownActivePatrols.Contains(unitGuid)", StringComparison.Ordinal) &&
                   lateWar.Contains("ShouldCountForeignAirPatroller(canObservePatroller, ReadForeignCollectionInvisible(col, simMe)) && IsUnitActivePatrol(", StringComparison.Ordinal) &&
                   stateCore.Contains("BuildOwnActivePatrollingUnitGuids(view)", StringComparison.Ordinal) &&
                   stateCore.Contains("unit.IsPatrolling == true ||", StringComparison.Ordinal) &&
                   stateCore.Contains("unit.Operations?.FlightState == \"Patrolling\" || sqPatrolling", StringComparison.Ordinal),
                "LateWarTelemetryExtractor.cs and StateExtractorCore.cs must cross-check active-patrol GUIDs and live native patrol state for own and observable foreign patrollers.");
        });
    }

    private static EmpireCompleteHumanView BuildWarRecoveryView()
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = Seat, Turn = Turn, SandboxFrame = 400,
                WorldWidth = Width, WorldHeight = Height,
                GameId = "offline-sr09-t147", LoadId = "local", IsAlive = true
            },
            Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = Width * Height }
        };
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 25, Column = 5, Row = 1, VisibilityState = "LiveVisible" });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 26, Column = 6, Row = 1, VisibilityState = "ExploredFogged" });
        return view;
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

    private static int CountBraces(string code)
    {
        int depth = 0;
        foreach (char c in code)
        {
            if (c == '{') depth++;
            else if (c == '}') depth--;
        }
        return depth;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR09-MilAirOps assertion failed: " + message);
    }
}
