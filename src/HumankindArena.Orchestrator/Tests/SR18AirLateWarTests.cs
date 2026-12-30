using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-18 Air &amp; Late-War audit tests:
/// - incompleteAir roster honesty across military:air, spawn/silo occupancy, and LiveStrikePanel;
/// - AirPatrolCoverageHelper Territory #0 retention, SR-08 inactive/0-GUID exclusion, and missing-explored honesty;
/// - Multi-squadron AA/interception/dogfight telemetry, NuclearStrikeDto (12 fields), OwnCarrierArmyGuid,
///   OwnTurnsToDepleteStealth, and LateWarTelemetryExtractor L1 frame-stable patrol guards.
/// </summary>
public static class SR18AirLateWarTests
{
    private const int Width = 20, Height = 10, Seat = 0, Turn = 356, Frame = 700;

    public static void Register(Action<string, Action> run)
    {
        run("SR18-AIR-1: incompleteAir honesty, spawn occupancy tags, and negative AirFieldsInProgressCount sentinel guard", () =>
        {
            var view = BuildBaseView();
            int siloTile = 2 * Width + 5;
            view.Map.ExploredTileCount = view.Map.VisibleTileCount = 1;
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = siloTile, Column = 5, Row = 2, TerritoryIndex = 0, VisibilityState = "LiveVisible"
            });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 0, OwnerEmpireIndex = Seat, Claimed = true, TotalTileCount = 1,
                AdminCenterTileIndex = siloTile, SettlementCenterTileIndex = siloTile
            });
            view.Military.MissileSiloTileIndices.Add(siloTile);
            var city = new SettlementCompleteState
            {
                SettlementGuid = 341UL, Name = "DemoCity", Status = "City", MainTerritoryIndex = 0
            };
            city.Districts.Add(new DistrictCompleteState
            {
                DistrictGuid = 9001UL, DefinitionName = "Extension_Base_MissileSilo",
                TileIndex = siloTile, Column = 5, Row = 2, Status = "Normal"
            });
            city.AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "AirUnit_Era6_Common_CruiseMissile", Category = "Missile",
                IsAvailable = false, FailureFlags = "NoMissileSpawnPointAvailable",
                FullFailureFlags = "NoMissileSpawnPointAvailable"
            });
            view.Settlements.Add(city);
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 457UL, OwnerEmpireIndex = Seat, Column = 5, Row = 2,
                TileIndex = siloTile, TerritoryIndex = 0, SquadronState = "Idle",
                UnitCount = 4, OwnRosterVerified = false,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 833UL, DefinitionName = "AirUnit_Fighter", IsPatrolling = true }
                }
            });
            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = Seat, Turn = Turn, SandboxFrame = Frame,
                OwnAirInfrastructure = new OwnAirInfrastructureDto
                {
                    AirFieldsInProgressCount = -1,
                    AirFieldsInProgressTileIndices = new List<int>()
                }
            };

            string air = EnginePanelInspector.InspectPanel(view, "military", "air", null, null, null, null, highCapacity: true);
            Assert(!air.Contains("TotalAirUnits=1 ", StringComparison.Ordinal) &&
                   !air.Contains("Patrolling (1/1)", StringComparison.Ordinal) &&
                   air.Contains("Roster incomplete", StringComparison.Ordinal) &&
                   air.Contains("Units=4,", StringComparison.Ordinal) &&
                   air.Contains("4u, 1/4 obs, unverified", StringComparison.Ordinal) &&
                   air.Contains("Airfields in progress: unknown", StringComparison.Ordinal) &&
                   !air.Contains("Airfields in progress: -1", StringComparison.Ordinal),
                $"incompleteAir and negative AirFieldsInProgressCount must render honestly:\n{air}");

            // Verified roster preserves compact "(1u)" occupancy format without unverified tag.
            view.Military.OwnSquadrons[0].UnitCount = 1;
            view.Military.OwnSquadrons[0].OwnRosterVerified = true;
            string verifiedAir = EnginePanelInspector.RenderAirSiteSummaryAndProductionForPolicy(view, PromptBudgetPolicy.HighCapacity1M70);
            Assert(verifiedAir.Contains("squadronId=457(1u)", StringComparison.Ordinal) &&
                   !verifiedAir.Contains("unverified", StringComparison.Ordinal),
                $"Verified squadron occupancy must stay compact:\n{verifiedAir}");
        });

        run("SR18-AIR-2: AirPatrolCoverageHelper keeps Territory #0, rejects 0-GUID/inactive SR-08 CAP, and guards empty ExploredTerritories", () =>
        {
            var view = BuildBaseView();
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 100UL, Name = "CapZero", Status = "City", MainTerritoryIndex = 0
            });
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 500UL, OwnerEmpireIndex = Seat, Column = 2, Row = 1, TileIndex = Width + 2,
                TerritoryIndex = 0, SquadronState = "Idle", UnitCount = 1, OwnRosterVerified = true,
                Units = new List<UnitCompleteState>
                {
                    new()
                    {
                        UnitGuid = 501UL, DefinitionName = "AirUnit_Fighter", IsPatrolling = false,
                        Operations = new UnitOperationsDto { FlightState = "Idle" }
                    }
                }
            });
            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = Seat, Turn = Turn, SandboxFrame = Frame,
                TerritoryAirPatrols = new List<TerritoryAirPatrolDto>
                {
                    new()
                    {
                        TerritoryIndex = 0,
                        OwnPatrollingUnitGuids = new List<ulong> { 0UL, 501UL },
                        ForeignPatrollingUnitCount = 0,
                        PatrollingUnitCount = 1
                    }
                }
            };

            string airNoExplored = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(airNoExplored.Contains("(0 own-covered)", StringComparison.Ordinal) &&
                   airNoExplored.Contains("1 uncovered own/contested", StringComparison.Ordinal),
                $"Territory #0 must be tracked and inactive/0-GUID units must not count as own-covered:\n{airNoExplored}");

            // When territory index is absent from both ExploredTerritories and Settlements, never falsely claim "0 uncovered".
            view.Settlements.Clear();
            view.LateWarTelemetry.TerritoryAirPatrols[0].TerritoryIndex = 7;
            string airUntracked = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(airUntracked.Contains("uncovered own/contested unknown (no explored territories)", StringComparison.Ordinal) &&
                   !airUntracked.Contains("; 0 uncovered own/contested", StringComparison.Ordinal),
                $"Empty ExploredTerritories must not claim 0 uncovered own/contested:\n{airUntracked}");
        });

        run("SR18-AIR-3: LiveStrikePanel refuses incompleteAir roster, marks partial foreign AA view, and tolerates null preview rows", () =>
        {
            var view = BuildBaseView();
            int srcTile = 1 * Width + 2;
            int dstTile = 1 * Width + 4;
            view.Map.ExploredTileCount = view.Map.VisibleTileCount = 2;
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = srcTile, Column = 2, Row = 1, TerritoryIndex = 1, VisibilityState = "LiveVisible"
            });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = dstTile, Column = 4, Row = 1, TerritoryIndex = 2,
                VisibilityState = "LiveVisible", VisibleArmyGuid = 900UL
            });
            var sq = new SquadronCompleteState
            {
                SquadronGuid = 700UL, OwnerEmpireIndex = Seat, Column = 2, Row = 1,
                TileIndex = srcTile, TerritoryIndex = 1, UnitCount = 4, OwnRosterVerified = false,
                IsLockedByBattle = false, IsLockedByAirStrike = false,
                Units = new List<UnitCompleteState>
                {
                    new()
                    {
                        UnitGuid = 701UL, DefinitionName = "AirUnit_Fighter",
                        OwnAbilityTags = new List<string> { "AirStrike" }
                    }
                }
            };
            view.Military.OwnSquadrons.Add(sq);
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 900UL, OwnerEmpireIndex = 1, TileIndex = dstTile, Column = 4, Row = 1,
                TerritoryIndex = 2, Name = "Partial Guard", UnitsTotalCount = 3,
                Units = new List<UnitCompleteState>
                {
                    new() { AntiAirCombatStrength = 12f }
                }
            });

            view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = Seat });
            view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 1 });
            int sent = 0;
            Task<StrikeAnswer?> FakeInspect(StrikeSelection q, CancellationToken _)
            {
                sent++;
                return Task.FromResult<StrikeAnswer?>(new StrikeAnswer
                {
                    Selection = q,
                    SandboxFrame = view.Meta.SandboxFrame,
                    Preview = new BombardPreviewDto
                    {
                        Available = true, IsValid = true, DamageActionType = "AirStrike",
                        AttackerEmpireIndex = Seat, CenterTileIndex = dstTile, FailureFlags = string.Empty,
                        Results = new List<BombardResultDto>
                        {
                            new()
                            {
                                TargetEntityType = "Army", TileIndex = dstTile, EntityGuid = 900UL,
                                EmpireIndex = 1, EntityName = "Partial Guard",
                                HealthDamageMinimum = 5m, HealthDamageMaximum = 10m
                            }
                        }
                    }
                });
            }

            var blocked = LiveStrikePanel.ReadAsync(
                view, Seat, Turn, "bombard:air_strike:700:701:4:1", null, FakeInspect, CancellationToken.None)
                .GetAwaiter().GetResult();
            Assert(!blocked.Succeeded && blocked.ErrorCode == "RosterIncomplete" && sent == 0 &&
                   blocked.Feedback.Contains("1/4 observed", StringComparison.Ordinal),
                $"Incomplete squadron roster must fail closed with RosterIncomplete:\n{blocked.Feedback}");

            // Once verified, preview accepts the valid Army row and marks partial foreign AA roster honestly.
            sq.UnitCount = 1;
            sq.OwnRosterVerified = true;
            var ok = LiveStrikePanel.ReadAsync(
                view, Seat, Turn, "bombard:air_strike:700:701:4:1", null, FakeInspect, CancellationToken.None)
                .GetAwaiter().GetResult();
            Assert(ok.Succeeded && sent == 1 &&
                   ok.Feedback.Contains("visible view (partial visible roster)", StringComparison.Ordinal) &&
                   ok.Feedback.Contains("#1 12", StringComparison.Ordinal) &&
                   ok.Feedback.Contains("Interception unknown.", StringComparison.Ordinal) &&
                   !ok.Feedback.Contains(" []", StringComparison.Ordinal),
                $"Verified strike preview must mark partial foreign AA roster:\n{ok.Feedback}");
        });

        run("SR18-AIR-4: NuclearStrikeDto (12 fields), OwnCarrierArmyGuid, OwnTurnsToDepleteStealth, and multi-squadron dogfight report gating", () =>
        {
            var nukeProps = typeof(NuclearStrikeDto).GetProperties().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Assert(nukeProps.Length == 12 &&
                   nukeProps.Contains(nameof(NuclearStrikeDto.OwnLauncherUnitGuid)) &&
                   nukeProps.Contains(nameof(NuclearStrikeDto.IsFirst)) &&
                   nukeProps.Contains(nameof(NuclearStrikeDto.IsFirstCapital)) &&
                   nukeProps.Contains(nameof(NuclearStrikeDto.IsCanceled)),
                $"NuclearStrikeDto must expose all 12 fields (got {nukeProps.Length}: {string.Join(", ", nukeProps)}).");

            var view = BuildBaseView();
            int tile = 2 * Width + 3;
            view.Map.ExploredTileCount = view.Map.VisibleTileCount = 1;
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = tile, Column = 3, Row = 2, TerritoryIndex = 1, VisibilityState = "LiveVisible"
            });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 1, OwnerEmpireIndex = Seat, Claimed = true, TotalTileCount = 1,
                AdminCenterTileIndex = tile, SettlementCenterTileIndex = tile
            });
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 5500UL, OwnerEmpireIndex = Seat, TileIndex = tile, Column = 3, Row = 2, TerritoryIndex = 1
            });
            var sq = new SquadronCompleteState
            {
                SquadronGuid = 5501UL, OwnerEmpireIndex = Seat, TileIndex = tile, Column = 3, Row = 2,
                TerritoryIndex = 1, SquadronState = "Idle", UnitCount = 1, OwnRosterVerified = true,
                OwnCarrierArmyGuid = 5500UL, OwnTurnsToDepleteStealth = 3,
                OwnStealthValueExact = 6m, OwnStealthMaxExact = 9m, OwnStealthRegenExact = -2m,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 5502UL, DefinitionName = "AirUnit_StealthBomber", IsPatrolling = false }
                }
            };
            view.Military.OwnSquadrons.Add(sq);
            view.Military.ActiveNuclearStrikes.Add(new NuclearStrikeDto
            {
                InstigatorEmpireIndex = Seat, TargetEmpireIndex = 1,
                TargetTileIndex = tile, TargetColumn = 3, TargetRow = 2,
                Radius = 2, TurnLaunched = Turn, TurnToTrigger = Turn + 1,
                OwnLauncherUnitGuid = 5502UL, IsFirst = true, IsFirstCapital = false, IsCanceled = false
            });
            view.Military.ActiveNuclearStrikes.Add(new NuclearStrikeDto
            {
                InstigatorEmpireIndex = 1, TargetEmpireIndex = Seat,
                TargetTileIndex = tile, TargetColumn = 3, TargetRow = 2,
                Radius = 2, TurnLaunched = Turn, TurnToTrigger = Turn + 1,
                OwnLauncherUnitGuid = 9999UL, IsFirst = false, IsFirstCapital = false, IsCanceled = true
            });

            string detail = EnginePanelInspector.FormatOwnSquadronTelemetryDetail(sq);
            Assert(detail.Contains("TurnsToDeplete=`3`", StringComparison.Ordinal),
                $"OwnTurnsToDepleteStealth must render cleanly: {detail}");
            Assert(ActionAvailabilityEvaluator.IsAllocatedNuclearStrike(view.Military.ActiveNuclearStrikes[0]),
                "Valid nuclear strike must pass IsAllocatedNuclearStrike.");

            var sbNuke = new StringBuilder();
            EnginePanelInspector.AppendActiveNuclearStrikesSection(sbNuke, view);
            string nukeText = sbNuke.ToString();
            Assert(nukeText.Contains("OwnLauncherUnitId=`5502`", StringComparison.Ordinal) &&
                   !nukeText.Contains("9999", StringComparison.Ordinal) &&
                   nukeText.Contains("IsFirst=`True`", StringComparison.Ordinal) &&
                   nukeText.Contains("IsFirstCapital=`False`", StringComparison.Ordinal) &&
                   nukeText.Contains("IsCanceled=`True`", StringComparison.Ordinal),
                $"Nuclear strike section must gate OwnLauncherUnitGuid strictly to instigator:\n{nukeText}");

            // Multi-squadron dogfight / shot-down initiator report passes SafeReport and PlayerViewBoundary.
            var dogfight = new OwnStrikeReport
            {
                Viewer = Seat, TileIndex = tile, Action = "AirStrike", AsInitiator = true,
                OwnFormation = 5501UL, OwnUnitIds = new List<ulong> { 5502UL },
                OwnAirLosses = 1, WasInDogfight = true,
                OwnHealthLostExact = 0.45m, OwnCombatStrengthLostExact = 18m
            };
            Assert(FieldIdentity.SafeReport(dogfight, Seat), "Dogfight initiator report must pass SafeReport.");
            view.Military.OwnStrikeReports.Add(dogfight);
            PlayerViewBoundary.Check(view, Seat, view.Meta.GameId, Turn);

            // Carrier army mismatch must trip PlayerViewBoundary.
            sq.OwnCarrierArmyGuid = 8888UL;
            bool threw = false;
            try { PlayerViewBoundary.Check(view, Seat, view.Meta.GameId, Turn); }
            catch (InvalidDataException) { threw = true; }
            Assert(threw, "Unbound OwnCarrierArmyGuid must trip PlayerViewBoundary.Check.");
        });

        run("SR18-AIR-5: LateWarTelemetryExtractor frame-stable patrol guards and SR-18 owned-file hygiene/caps/C# 7.3", () =>
        {
            string root = FindRepoRoot();
            string liveStrike = ReadRepo(root, "src/HumankindArena.Orchestrator/Tools/LiveStrikePanel.cs");
            Assert(liveStrike.Contains("if (r==null)continue;", StringComparison.Ordinal) &&
                   liveStrike.Contains("string.IsNullOrWhiteSpace(siteKind)?\"\":\" [\"+siteKind+\"]\"", StringComparison.Ordinal) &&
                   liveStrike.Contains("Explain(\"RosterIncomplete\",", StringComparison.Ordinal),
                "LiveStrikePanel.cs must guard null preview rows, empty ObservedSite.Kind brackets, and incomplete rosters.");

            string lateWar = ReadRepo(root, "src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs");
            Assert(lateWar.Contains("int frame = hasL1 ? l1Pool.Frame : -1;", StringComparison.Ordinal) &&
                   lateWar.Contains("if (!hasL1 || l1Pool.Frame == frame) return map;", StringComparison.Ordinal) &&
                   lateWar.Contains("if (livePatrol == null || (livePatrol.TryGetValue(guid, out bool live) && !live)) return false;", StringComparison.Ordinal) &&
                   lateWar.Contains("return livePatrol.TryGetValue(guid, out bool known) && known;", StringComparison.Ordinal) &&
                   lateWar.Contains("if (ownGuids.Count > 1) ownGuids.Sort();", StringComparison.Ordinal),
                "LateWarTelemetryExtractor.cs must keep L1 frame-stable patrol reads and fail-closed catch behavior.");

            var checks = new (string Rel, bool CheckCs73, int MaxLines)[]
            {
                ("src/HumankindArena.CliHost/Panels/AirProduction.cs", false, 970),
                ("src/HumankindArena.CliHost/Panels/AirPatrolCoverageHelper.cs", false, 1000),
                ("src/HumankindArena.Orchestrator/Tools/LiveStrikePanel.cs", false, 980),
                ("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs", true, 800),
                ("src/HumankindArena.Orchestrator/Tests/SR18AirLateWarTests.cs", false, 1000)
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
                Assert(CountBraces(stripped) == 0 && CountChars(stripped, '(', ')') == 0 && CountChars(stripped, '[', ']') == 0,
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

    private static EmpireCompleteHumanView BuildBaseView() => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = Seat, Turn = Turn, SandboxFrame = Frame,
            WorldWidth = Width, WorldHeight = Height,
            GameId = "offline-sr18-air", LoadId = "local", IsAlive = true,
            BridgeVersion = ArenaRelease.Current, NumberOfMajorEmpires = 4,
            FameLeaderboardEnabled = true
        },
        Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = Width * Height }
    };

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

    private static int CountBraces(string code) => CountChars(code, '{', '}');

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
            throw new InvalidOperationException("SR18-AirLateWar assertion failed: " + message);
    }
}
