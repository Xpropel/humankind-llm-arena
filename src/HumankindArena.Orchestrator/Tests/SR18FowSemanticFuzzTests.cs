using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-18 semantic fallback, sentinel, coercion, secondary-evidence, and boundary-hint regression guards.
    /// Locks in verified-clean adversarial invariants covering A02 (air_strike), R23 (status durations),
    /// B09 (placement preview hints), BuyoutEvidence (null/incomplete queues), R04 (RenounceGrievance),
    /// R08 / PlayerViewBoundary (unknown counts and forbidden fields), and source-level sentinel locks.
    /// Companion audit: audits/SR18_3905_semantic_fallback_audit.{md,json}.
    /// </summary>
    public static class SR18FowSemanticFuzzTests
    {
        private const int MaxTestLines = 1000;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR18-SF-1: air_strike stays PendingOrUnverified on MP drop, concurrent target damage, lock, or mismatched report (A02)", () =>
            {
                static EmpireCompleteHumanView BuildAirView(int frame, decimal mp, bool locked, float targetHp, string flightState) => new()
                {
                    Meta = new TurnMetaAndVictoryState
                    {
                        GameId = "sr18-air-g", LoadId = "sr18-air-l", BridgeVersion = "0.6.20",
                        EmpireIndex = 0, Turn = 148, SandboxFrame = frame, WorldWidth = 40, WorldHeight = 40
                    },
                    UnavailableSections = new List<string>(),
                    Map = new MapVisionState
                    {
                        HexTilesIncluded = true,
                        ExploredHexTiles = new List<HexTileCompleteState>
                        {
                            new() { TileIndex = 41, Column = 1, Row = 1, TerritoryIndex = 1, VisibilityState = "LiveVisible" },
                            new() { TileIndex = 42, Column = 2, Row = 1, TerritoryIndex = 1, VisibilityState = "LiveVisible", VisibleArmyGuid = 9001UL }
                        }
                    },
                    Military = new MilitaryCompleteState
                    {
                        OwnSquadrons = new List<SquadronCompleteState>
                        {
                            new()
                            {
                                SquadronGuid = 5001UL, OwnerEmpireIndex = 0, TileIndex = 41, Column = 1, Row = 1,
                                UnitCount = 1, OwnRosterVerified = true, IsLockedByAirStrike = locked,
                                Units = new List<UnitCompleteState>
                                {
                                    new()
                                    {
                                        UnitGuid = 6001UL, DefinitionName = "Unit_Fighter",
                                        MovementRatio = (float)mp, MovementRatioExact = mp, HealthRatio = 1f,
                                        OwnAbilityTags = new List<string> { "AirStrike" },
                                        Operations = new UnitOperationsDto { FlightState = flightState }
                                    }
                                }
                            }
                        },
                        VisibleForeignArmies = new List<ArmyCompleteState>
                        {
                            new()
                            {
                                ArmyGuid = 9001UL, OwnerEmpireIndex = 1, TileIndex = 42, Column = 2, Row = 1,
                                HealthRatio = targetHp, UnitsTotalCount = 1,
                                Units = new List<UnitCompleteState> { new() { DefinitionName = "Unit_Infantry", HealthRatio = targetHp } }
                            }
                        },
                        OwnStrikeReports = new List<OwnStrikeReport>(),
                        ReportAcknowledgements = new List<PendingReportAck>()
                    }
                };

                var cmd = new GameActionCommandDto
                {
                    ActionId = "air-sf-1", ActionType = "air_strike",
                    Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["squadronGuid"] = "5001", ["unitGuids"] = "6001", ["tileIndex"] = "42"
                    }
                };
                var ticket = new GameActionResultDto
                {
                    ActionId = "air-sf-1", ActionType = "air_strike", OrderType = "OrderCreateAirStrike",
                    Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid"
                };

                var before = BuildAirView(100, 1m, false, 1.0f, "Idle");
                var afterMpAndDamage = BuildAirView(105, 0m, true, 0.25f, "OnMission");
                var res = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, afterMpAndDamage);
                Assert(res.Outcome == OrderOutcomeKind.PendingOrUnverified,
                    "air_strike must stay PendingOrUnverified on MP drop + concurrent target damage + lock without matching report.");
                Assert(res.Feedback.Contains("Unconfirmed", StringComparison.OrdinalIgnoreCase) ||
                       res.Feedback.Contains("No matching result report", StringComparison.OrdinalIgnoreCase) ||
                       res.Feedback.Contains("Pending verification for air_strike.", StringComparison.OrdinalIgnoreCase),
                    "air_strike pending feedback must state unconfirmed/pending verification.");

                var mismatchTicket = new GameActionResultDto
                {
                    ActionId = "air-sf-1", ActionType = "air_strike", OrderType = "OrderCreateAirStrike",
                    Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid",
                    ObservedAirReport = new ObservedAirMission
                    {
                        ActionId = "air-sf-1", GameId = "sr18-air-g", LoadId = "sr18-air-l",
                        Turn = 148, Viewer = 0, ObservedAtFrame = 105, SourceReportId = new string('a', 64),
                        SquadronGuid = 5001UL, OwnUnitIds = new[] { 6001UL }, TileIndex = 43
                    }
                };
                var mismatchRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, mismatchTicket, before, afterMpAndDamage);
                Assert(mismatchRes.Outcome == OrderOutcomeKind.PendingOrUnverified,
                    "air_strike with mismatched ObservedAirReport.TileIndex must remain PendingOrUnverified.");
            });

            run("SR18-SF-2: FormatActiveStatusDuration blocks R23 initial-duration permanent mislabel and negative sentinels", () =>
            {
                Assert(LateTelemetryInlineSummaries.FormatActiveStatusDuration(null) == "unknown",
                    "null ActiveStatusDto must render unknown.");
                Assert(LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = -1, InitialDuration = 5 }) == "unknown",
                    "RemainingTurns=-1 must render unknown.");
                Assert(LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = -297, InitialDuration = int.MaxValue }) == "unknown",
                    "Negative RemainingTurns must render unknown even with InitialDuration=int.MaxValue.");
                Assert(LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = int.MinValue, InitialDuration = int.MaxValue }) == "unknown",
                    "int.MinValue RemainingTurns must render unknown.");
                Assert(LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = int.MaxValue, InitialDuration = int.MaxValue }) == "permanent",
                    "RemainingTurns=int.MaxValue must render permanent.");
                string finiteInitPerm = LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 5, InitialDuration = int.MaxValue });
                Assert(finiteInitPerm != "permanent" && finiteInitPerm.Contains("5t", StringComparison.Ordinal),
                    "Finite RemainingTurns with InitialDuration=int.MaxValue must NOT render permanent: " + finiteInitPerm);
                string finiteBillion = LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 1_000_000_000, InitialDuration = 1_000_000_000 });
                Assert(finiteBillion != "permanent" && finiteBillion.Contains("1000000000", StringComparison.Ordinal),
                    "Finite 1_000_000_000 duration must NOT be misclassified as permanent: " + finiteBillion);
            });

            run("SR18-SF-3: FormatPlacementBreakdown refuses to point LLMs to unavailable OverallFims/EngineNetDelta (B09)", () =>
            {
                var tile = new DistrictPlacementOptionDto
                {
                    TileIndex = 42, Column = 2, Row = 1,
                    BreakdownRequestStatus = "Completed",
                    BreakdownDistrictGain = new FimsDto { Industry = 3f },
                    NativeNetDelta = null,
                    RelocationLoss = null
                };
                string text = LiveMapDatabase.FormatPlacementBreakdown(tile, 2, 1);
                Assert(text.Contains("no summed net delta is available in any other tool", StringComparison.OrdinalIgnoreCase),
                    "Missing NativeNetDelta must explicitly say no summed net delta exists in any other tool.");
                Assert(text.Contains("do NOT re-query hunting for one", StringComparison.OrdinalIgnoreCase),
                    "Missing NativeNetDelta must discourage re-query loops.");
                Assert(!text.Contains("use EngineNetDelta directly", StringComparison.OrdinalIgnoreCase),
                    "Missing NativeNetDelta must NOT tell the model to use EngineNetDelta directly.");
            });

            run("SR18-SF-4: BuyoutEvidence fails closed on null UnavailableSections, null queue rows, and length mismatch", () =>
            {
                static EmpireCompleteHumanView BuildBuyoutView(int frame, List<string>? unavail, List<QueuedConstructionDto?>? queue, int? obsLen)
                {
                    var v = new EmpireCompleteHumanView
                    {
                        Meta = new TurnMetaAndVictoryState
                        {
                            GameId = "sr18-buy-g", LoadId = "sr18-buy-l", BridgeVersion = "0.6.20",
                            EmpireIndex = 0, Turn = 148, SandboxFrame = frame, WorldWidth = 40, WorldHeight = 40
                        },
                        UnavailableSections = unavail!,
                        Settlements = new List<SettlementCompleteState>
                        {
                            new()
                            {
                                SettlementGuid = 700UL, Status = "City",
                                ConstructionQueue = queue != null ? queue.Select(x => x!).ToList() : null!,
                                ObservedConstructionQueueLength = obsLen
                            }
                        }
                    };
                    return v;
                }

                var cmd = new GameActionCommandDto
                {
                    ActionId = "buy-sf-1", ActionType = "buyout_construction",
                    Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["settlementGuid"] = "700", ["constructionId"] = "901", ["constructionIndex"] = "0", ["currency"] = "Money"
                    }
                };
                var baseProof = new OwnBuyoutCompletionDto
                {
                    ActionId = "buy-sf-1", GameId = "sr18-buy-g", LoadId = "sr18-buy-l",
                    ViewerEmpireIndex = 0, Turn = 148, SettlementGuid = 700UL, ConstructionId = 901UL,
                    DefinitionName = "Extension_Base_Industry", OrderType = "OrderBuyoutConstructionAt",
                    OrderCurrencyType = "Money", HasBeenBuyWith = "Money", HasBeenBoughtOut = true,
                    Completed = true, FailureFlags = "None", MoneyPaidExact = 100m
                };
                var ticket = new GameActionResultDto
                {
                    ActionId = "buy-sf-1", ActionType = "buyout_construction", OrderType = "OrderBuyoutConstructionAt",
                    Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid", ObservedBuyout = baseProof
                };
                var okBefore = BuildBuyoutView(10, new List<string>(), new List<QueuedConstructionDto?> { new() { QueueIndex = 0, ConstructionId = 901UL, DefinitionName = "Extension_Base_Industry", TargetTileIndex = -1 } }, 1);
                var nullUnavailAfter = BuildBuyoutView(11, null, new List<QueuedConstructionDto?>(), 0);
                var nullRowAfter = BuildBuyoutView(11, new List<string>(), new List<QueuedConstructionDto?> { null }, 1);
                var mismatchLenAfter = BuildBuyoutView(11, new List<string>(), new List<QueuedConstructionDto?>(), 1);

                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, okBefore, nullUnavailAfter).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    "null UnavailableSections must fail closed without throwing.");
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, okBefore, nullRowAfter).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    "null queue row must fail closed without throwing.");
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, okBefore, mismatchLenAfter).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    "ObservedConstructionQueueLength mismatch must fail closed.");

                var projProof = new OwnBuyoutCompletionDto
                {
                    ActionId = "buy-sf-1", GameId = "sr18-buy-g", LoadId = "sr18-buy-l",
                    ViewerEmpireIndex = 0, Turn = 148, SettlementGuid = 700UL, ConstructionId = 901UL,
                    DefinitionName = "Participation_Project", OrderType = "OrderBuyoutConstructionWithPopulationAt",
                    HasBeenBuyWith = "Population", PopulationInvested = 2,
                    Project = new OwnProjectBuyoutDto { DefinitionName = "Project_Test", Status = "Completed", BuyOutType = "Population", FailureFlags = "None" }
                };
                var projTicket = new GameActionResultDto
                {
                    ActionId = "buy-sf-1", ActionType = "buyout_construction", OrderType = "OrderBuyoutConstructionWithPopulationAt",
                    Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid", ObservedBuyout = projProof
                };
                var nullUnavailBefore = BuildBuyoutView(10, null, new List<QueuedConstructionDto?>(), 0);
                var projRes1 = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, projTicket, nullUnavailBefore, BuildBuyoutView(11, new List<string>(), new List<QueuedConstructionDto?>(), 0));
                var projRes2 = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, projTicket, okBefore, nullUnavailAfter);
                Assert(projRes1.Outcome == OrderOutcomeKind.PendingOrUnverified && projRes2.Outcome == OrderOutcomeKind.PendingOrUnverified,
                    "Shared-project buyout must fail closed without throwing when UnavailableSections is null on before or after.");
            });

            run("SR18-SF-5: RenounceGrievance stays PendingOrUnverified on expiry, override, unlinked, or stale frame (R04)", () =>
            {
                static EmpireCompleteHumanView BuildGrievanceView(int frame, List<GrievanceDto> rows) => new()
                {
                    Meta = new TurnMetaAndVictoryState
                    {
                        GameId = "sr18-gr-g", LoadId = "sr18-gr-l", BridgeVersion = "0.6.20",
                        EmpireIndex = 0, Turn = 148, SandboxFrame = frame, WorldWidth = 40, WorldHeight = 40, NumberOfMajorEmpires = 4
                    },
                    UnavailableSections = new List<string>(),
                    Diplomacy = new DiplomacyCompleteState
                    {
                        GrievanceViewerEmpireIndex = 0,
                        MajorRelations = new List<MajorDiplomaticRelationDto>
                        {
                            new() { OtherEmpireIndex = 1, DiplomaticState = "Peace" }
                        },
                        Grievances = rows
                    }
                };
                static GrievanceDto MakeGrievance(string status, bool? renounced, bool? overridden, int linked) => new()
                {
                    Index = 3, AggrievedEmpireIndex = 0, OffenderEmpireIndex = 1, TurnCreated = 140,
                    GrievanceType = "BorderViolation", Status = status, MaxDuration = 10,
                    TargetTerritoryIndex = 5, Renounced = renounced, OverridedByDemand = overridden,
                    LinkedDemandIndex = linked, MoneyValue = 50f, MoneyValueExact = 50m
                };

                var cmd = new GameActionCommandDto
                {
                    ActionId = "gr-sf-1", ActionType = "grievance_action",
                    Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["action"] = "RenounceGrievance", ["otherEmpireIndex"] = "1", ["grievanceIndex"] = "3"
                    }
                };
                var ticket = new GameActionResultDto
                {
                    ActionId = "gr-sf-1", ActionType = "grievance_action", OrderType = "OrderExecuteGrievanceAction",
                    Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid"
                };
                var before = BuildGrievanceView(20, new List<GrievanceDto> { MakeGrievance("Active", false, false, -1) });

                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, BuildGrievanceView(25, new List<GrievanceDto>())).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    "Disappeared/expired grievance must stay PendingOrUnverified.");
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, BuildGrievanceView(25, new List<GrievanceDto> { MakeGrievance("Renounced", true, true, -1) })).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    "OverridedByDemand=true must stay PendingOrUnverified.");
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, BuildGrievanceView(25, new List<GrievanceDto> { MakeGrievance("Renounced", false, false, -1) })).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    "Renounced=false must stay PendingOrUnverified.");
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, BuildGrievanceView(25, new List<GrievanceDto> { MakeGrievance("Renounced", true, false, 2) })).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    "LinkedDemandIndex>=0 must stay PendingOrUnverified.");
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, BuildGrievanceView(20, new List<GrievanceDto> { MakeGrievance("Renounced", true, false, -1) })).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    "Stale SandboxFrame must stay PendingOrUnverified.");
            });

            run("SR18-SF-6: PlayerViewBoundary rejects leaked WorldSeed/ValidPlacementSiteCount and Ransack/CutForest fail closed", () =>
            {
                static EmpireCompleteHumanView BuildBaseView(int frame, string? unavail = null) => new()
                {
                    Meta = new TurnMetaAndVictoryState
                    {
                        GameId = "sr18-pb-g", LoadId = "sr18-pb-l", BridgeVersion = "0.6.20",
                        EmpireIndex = 0, Turn = 148, SandboxFrame = frame, WorldWidth = 40, WorldHeight = 40,
                        NumberOfMajorEmpires = 4, IsAlive = true
                    },
                    UnavailableSections = unavail == null ? new List<string>() : new List<string> { unavail },
                    Economy = new EconomyAndResourcesState { MoneyStock = 0f, InfluenceStock = 0f, Resources = new() },
                    Map = new MapVisionState
                    {
                        HexTilesIncluded = true, TotalWorldTiles = 1600, ExploredTileCount = 0, VisibleTileCount = 0,
                        ExploredHexTiles = new List<HexTileCompleteState>(),
                        ExploredTerritories = new List<TerritoryCompleteState>()
                    },
                    Military = new MilitaryCompleteState
                    {
                        OwnArmies = new List<ArmyCompleteState>(),
                        VisibleForeignArmies = new List<ArmyCompleteState>(),
                        ActiveRansacks = new List<ActiveRansackDto>()
                    }
                };

                var seedLeak = BuildBaseView(5);
                seedLeak.Meta.WorldSeed = 42;
                AssertThrows<InvalidDataException>(() => PlayerViewBoundary.Check(seedLeak, 0, "sr18-pb-g", 148),
                    "PlayerViewBoundary must reject non-null WorldSeed on Bridge 0.6.20.");

                var wonderLeak = BuildBaseView(5);
                wonderLeak.WondersAndProjects = new()
                {
                    ArtificialWonders = new List<ArtificialWonderDto>
                    {
                        new() { DefinitionName = "Wonder_Test", ValidPlacementSiteCount = 3 }
                    }
                };
                AssertThrows<InvalidDataException>(() => PlayerViewBoundary.Check(wonderLeak, 0, "sr18-pb-g", 148),
                    "PlayerViewBoundary must reject empire-wide ValidPlacementSiteCount on Bridge 0.6.20.");

                var clean = BuildBaseView(5);
                PlayerViewBoundary.Check(clean, 0, "sr18-pb-g", 148);

                var ransackCmd = new GameActionCommandDto
                {
                    ActionId = "rk-sf-1", ActionType = "ransack_tile",
                    Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["armyGuid"] = "100", ["tileIndex"] = "10", ["stop"] = "false"
                    }
                };
                var ransackTicket = new GameActionResultDto
                {
                    ActionId = "rk-sf-1", ActionType = "ransack_tile", OrderType = "OrderRansack",
                    Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid"
                };
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, ransackCmd, ransackTicket, clean, BuildBaseView(5)).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    "ransack_tile must fail closed on stale frame.");
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, ransackCmd, ransackTicket, clean, BuildBaseView(6, "Military")).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    "ransack_tile must fail closed on incomplete UnavailableSections.");

                var cutCmd = new GameActionCommandDto
                {
                    ActionId = "cf-sf-1", ActionType = "cut_forest",
                    Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["armyGuid"] = "100", ["tileIndex"] = "10", ["stop"] = "false"
                    }
                };
                var cutTicket = new GameActionResultDto
                {
                    ActionId = "cf-sf-1", ActionType = "cut_forest", OrderType = "OrderCutForest",
                    Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid"
                };
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cutCmd, cutTicket, clean, BuildBaseView(6, "Military")).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    "cut_forest must fail closed on incomplete UnavailableSections.");
            });

            run("SR18-SF-7: Source-level locks on fixed semantic boundaries and self-hygiene check", () =>
            {
                string root = FindRepoRoot();

                string fieldOps = ReadUtf8(root, "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/FieldOperationEvidence.cs");
                int airStart = fieldOps.IndexOf("if (op==\"air_strike\")", StringComparison.Ordinal);
                int airEnd = fieldOps.IndexOf("if (op.EndsWith(\"_strike\"", StringComparison.Ordinal);
                Assert(airStart > 0 && airEnd > airStart, "Could not locate air_strike block in FieldOperationEvidence.cs.");
                string airBlock = fieldOps.Substring(airStart, airEnd - airStart);
                Assert(!airBlock.Contains("HasSecondaryAirStrikeEvidence", StringComparison.Ordinal),
                    "FieldOperationEvidence air_strike block must never promote HasSecondaryAirStrikeEvidence.");

                string buyout = ReadUtf8(root, "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BuyoutEvidence.cs");
                int checkPos = buyout.IndexOf("HasCompleteBuyoutView(before,", StringComparison.Ordinal);
                int projPos = buyout.IndexOf("if (proof.Project!=null)", StringComparison.Ordinal);
                Assert(checkPos > 0 && projPos > checkPos,
                    "BuyoutEvidence must run HasCompleteBuyoutView before proof.Project != null.");

                string statusFmt = ReadUtf8(root, "src/HumankindArena.CliHost/Panels/LateTelemetryInlineSummaries.cs");
                Assert(statusFmt.Contains("IsPermanentStatusDuration(ActiveStatusDto st) =>\n        st.RemainingTurns == PermanentStatusDurationSentinel;", StringComparison.Ordinal),
                    "IsPermanentStatusDuration must compare RemainingTurns, never InitialDuration.");

                string mapInputs = ReadUtf8(root, "src/HumankindArena.CliHost/Map/MapDynamicInputs.cs");
                Assert(mapInputs.Contains("no summed net delta is available in any other tool", StringComparison.Ordinal),
                    "MapDynamicInputs must retain B09 guardrail text.");

                string boundary = ReadUtf8(root, "src/HumankindArena.Orchestrator/PlayerViewBoundary.cs");
                Assert(boundary.Contains("w.ValidPlacementSiteCount.HasValue", StringComparison.Ordinal) &&
                       boundary.Contains("m.WorldSeed.HasValue", StringComparison.Ordinal) &&
                       boundary.Contains("r.TurnCompleted.HasValue", StringComparison.Ordinal),
                    "PlayerViewBoundary must retain ValidPlacementSiteCount, WorldSeed, and TurnCompleted checks.");

                string selfPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR18FowSemanticFuzzTests.cs");
                byte[] raw = File.ReadAllBytes(selfPath);
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), "BOM detected in SR18FowSemanticFuzzTests.cs.");
                Assert(!raw.Contains((byte)'\r'), "CRLF detected in SR18FowSemanticFuzzTests.cs.");
                string selfText = Utf8NoBom.GetString(raw);
                Assert(CountLines(selfText) <= MaxTestLines, "SR18FowSemanticFuzzTests.cs exceeds line cap.");
                Assert(!selfText.Contains("sk-" + "st-", StringComparison.Ordinal), "Forbidden prefix in SR18FowSemanticFuzzTests.cs.");
                Assert(!selfText.Contains("GetValue" + "OrDefault", StringComparison.Ordinal), "Forbidden nullable dict helper in SR18FowSemanticFuzzTests.cs.");
                Assert(!selfText.Contains("?" + "? 0", StringComparison.Ordinal), "Unchecked null-zero fallback forbidden in SR18FowSemanticFuzzTests.cs.");
                Assert(!selfText.Contains("?" + "? int.MaxValue", StringComparison.Ordinal), "Unchecked MaxValue fallback forbidden in SR18FowSemanticFuzzTests.cs.");
                Assert(!selfText.Contains("catch {" + " }", StringComparison.Ordinal), "Empty catch forbidden in SR18FowSemanticFuzzTests.cs.");
            });
        }

        private static string ReadUtf8(string root, string rel) =>
            File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), Utf8NoBom);

        private static int CountLines(string text)
        {
            if (text.Length == 0) return 0;
            int n = 1;
            for (int i = 0; i < text.Length; i++) if (text[i] == '\n') n++;
            if (text[text.Length - 1] == '\n') n--;
            return n;
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException(msg);
        }

        private static void AssertThrows<TEx>(Action action, string msg) where TEx : Exception
        {
            try
            {
                action();
            }
            catch (TEx)
            {
                return;
            }
            throw new InvalidOperationException(msg);
        }

        private static string FindRepoRoot()
        {
            string? dir = AppContext.BaseDirectory;
            for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "HumankindLLMArena.sln")))
                    return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }
            dir = Directory.GetCurrentDirectory();
            for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "HumankindLLMArena.sln")))
                    return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }
            throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
        }
    }
}
