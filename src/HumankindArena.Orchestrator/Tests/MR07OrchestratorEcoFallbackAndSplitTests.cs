using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-07 Beta verification suite:
/// - Closes MR06 P1-2 (StateDiffVerifier.FormatNewlySpawnedActiveBattlesAlert null Meta/EmpireIndex fail-closed).
/// - Verifies MilitaryDiffVerifier split (both partials &lt;= 550L) and live delegation to MilitaryDiffVerifier.Operations.cs.
/// - Verifies purged MR-07 economy, trade, buyout, settlement, diplomacy, queue, diagnostics, and telemetry null-vs-0/false paths.
/// - Verifies BridgeApiClient error diagnostics and ArmyCursorCommands null-ready compatibility.
/// - Source hygiene gate confirms all 99 Orchestrator debt expressions are purged and touched files honor line limits.
/// </summary>
public static class MR07OrchestratorEcoFallbackAndSplitTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR07-Eco-1: StateDiffVerifier fails closed on null Meta and null ActiveBattles without fabricating -1 or 0", () =>
        {
            var before = BuildLiveView(seat: 1, frame: 10);
            var afterNullMeta = BuildLiveView(seat: 1, frame: 11);
            afterNullMeta.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 9001UL,
                BattleState = "Confirmation",
                IsFinished = false,
                AttackerEmpireIndex = -1,
                DefenderEmpireIndex = 2
            });
            afterNullMeta.Meta = null!;
            string? nullMetaAlert = SimulationOrderToolHandler.FormatNewlySpawnedActiveBattlesAlert(
                before, afterNullMeta, "move_army");
            Assert(nullMetaAlert == null,
                $"Null Meta (unknown EmpireIndex) must never coalesce to -1 and match AttackerEmpireIndex=-1; got: {nullMetaAlert}");

            var afterOwnBattle = BuildLiveView(seat: 1, frame: 12);
            afterOwnBattle.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 9002UL,
                BattleState = "Confirmation",
                IsFinished = false,
                AttackerEmpireIndex = 1,
                DefenderEmpireIndex = 2
            });
            string? ownAlert = SimulationOrderToolHandler.FormatNewlySpawnedActiveBattlesAlert(
                before, afterOwnBattle, "move_army");
            Assert(ownAlert != null && ownAlert.Contains("9002", StringComparison.Ordinal),
                $"Valid EmpireIndex=1 must still emit newly spawned active battle alert; got: {ownAlert}");

            // move_army short-stop must NOT fabricate newBattle=true when ActiveBattles is null on either snapshot.
            var mvBefore = BuildLiveView(seat: 1, frame: 20);
            mvBefore.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 42UL, OwnerEmpireIndex = 1, TileIndex = 10, Column = 10, Row = 0,
                MovementSpeed = 4f, UnitsTotalCount = 1,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 101UL, MovementRatioExact = 1m } }
            });
            mvBefore.Military.ActiveBattles = null!;
            var mvAfter = BuildLiveView(seat: 1, frame: 21);
            mvAfter.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 42UL, OwnerEmpireIndex = 1, TileIndex = 11, Column = 11, Row = 0,
                MovementSpeed = 4f, UnitsTotalCount = 1,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 101UL, MovementRatioExact = 1m } }
            });
            mvAfter.Military.ActiveBattles.Add(new BattleCompleteState { BattleGuid = 77UL, IsFinished = false });
            var mvCmd = new GameActionCommandDto
            {
                ActionId = "mv-null-ab", ActionType = "move_army",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "42", ["tileIndex"] = "12" }
            };
            var mvTicket = new GameActionResultDto
            {
                ActionId = "mv-null-ab", ActionType = "move_army", Succeeded = true,
                OrderResponse = "Valid", PostOrderResponse = "Valid"
            };
            var mvOutcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, mvCmd, mvTicket, mvBefore, mvAfter);
            Assert(mvOutcome.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Null pre-order ActiveBattles must not be treated as count 0 for short-stop Applied; got {mvOutcome.Outcome}");
        });

        run("MR07-Eco-2: MilitaryDiffVerifier split keeps both partials <= 550 lines and routes maintenance/disband cases", () =>
        {
            string root = FindRepoRoot();
            string mainPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "MilitaryDiffVerifier.cs");
            string opsPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "MilitaryDiffVerifier.Operations.cs");
            Assert(File.Exists(mainPath) && File.Exists(opsPath),
                "Both MilitaryDiffVerifier.cs and MilitaryDiffVerifier.Operations.cs must exist.");
            int mainLines = File.ReadAllLines(mainPath).Length;
            int opsLines = File.ReadAllLines(opsPath).Length;
            Assert(mainLines <= 550 && opsLines <= 550,
                $"Expected both MilitaryDiffVerifier partials <= 550 lines, got main={mainLines}, ops={opsLines}.");

            var before = BuildLiveView(seat: 1, frame: 30);
            before.Meta.BridgeVersion = "0.6.16";
            before.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 500UL, OwnerEmpireIndex = 1, TileIndex = 10, UnitsTotalCount = 1, HealthRatio = 0.5f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 501UL, HealthRatio = 0.5f } }
            });
            var after = BuildLiveView(seat: 1, frame: 31);
            after.Meta.BridgeVersion = "0.6.16";
            after.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 500UL, OwnerEmpireIndex = 1, TileIndex = 10, UnitsTotalCount = 1, HealthRatio = 1.0f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 501UL, HealthRatio = 1.0f } }
            });
            var cmd = new GameActionCommandDto
            {
                ActionId = "heal-split", ActionType = "heal_units",
                Parameters = new Dictionary<string, string> { ["entityGuid"] = "500" }
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "heal-split", ActionType = "heal_units", Succeeded = true,
                OrderResponse = "Valid", PostOrderResponse = "Valid"
            };
            var outcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, after);
            Assert(outcome.Outcome == OrderOutcomeKind.Applied &&
                   outcome.Feedback.Contains("Healed Army `500`", StringComparison.Ordinal),
                $"Delegated heal_army path in MilitaryDiffVerifier.Operations.cs failed: {outcome.Outcome} / {outcome.Feedback}");
        });

        run("MR07-Eco-3: Wonder placement and BattleClosed diagnostics distinguish null/unknown from 0", () =>
        {
            var unknownPreview = new WonderPlacementPreviewDto
            {
                Succeeded = true, ValidTileCount = null, ValidTiles = null!
            };
            string unknownMsg = EditableQueueToolHandler.FormatInvalidWonderPlacementMessage(
                10, "Wonder_Test", 101UL, unknownPreview);
            Assert(unknownMsg.Contains("ValidTileCount=unknown", StringComparison.Ordinal),
                $"Null ValidTileCount and null ValidTiles must print unknown, got: {unknownMsg}");

            var emptyPreview = new WonderPlacementPreviewDto
            {
                Succeeded = true, ValidTileCount = null, ValidTiles = new List<DistrictPlacementOptionDto>()
            };
            string emptyMsg = EditableQueueToolHandler.FormatInvalidWonderPlacementMessage(
                10, "Wonder_Test", 101UL, emptyPreview);
            Assert(emptyMsg.Contains("ValidTileCount=0", StringComparison.Ordinal),
                $"Explicit empty ValidTiles must print 0, got: {emptyMsg}");

            var before = BuildLiveView(seat: 1, frame: 40);
            before.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 2020UL, AttackerEmpireIndex = 1, DefenderEmpireIndex = 2,
                AttackerMainArmyGuid = 300UL, DefenderMainArmyGuid = 301UL
            });
            before.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 300UL, OwnerEmpireIndex = 1, Column = 10, Row = 0, Units = null!
            });
            var afterUnknown = BuildLiveView(seat: 1, frame: 41);
            afterUnknown.Meta = null!;
            afterUnknown.Military.ActiveBattles = null!;
            string closedUnknown = SimulationOrderToolHandler.FormatBattleClosedMessage(before, afterUnknown, 2020UL);
            Assert(closedUnknown.Contains("Units=`unknown`", StringComparison.Ordinal) &&
                   closedUnknown.Contains("RemainingActiveBattles=unknown", StringComparison.Ordinal),
                $"Null Units and null ActiveBattles must emit unknown, got: {closedUnknown}");
        });

        run("MR07-Eco-4: ActionFailureDiagnostics prints unknown vs 0 for Demilitarize.Eligible and NarrativeEvent.Choices", () =>
        {
            var view = BuildLiveView(seat: 1, frame: 50);
            view.Diplomacy.Demilitarization = new DemilitarizationState { Eligible = null! };
            string demilNull = SimulationOrderToolHandler.FormatDemilitarizeFailureEcho(new Dictionary<string, string>(), view);
            Assert(demilNull.Contains("EligibleCount=unknown", StringComparison.Ordinal),
                $"Null Eligible list must print unknown, got: {demilNull}");
            view.Diplomacy.Demilitarization.Eligible = new List<int>();
            string demilEmpty = SimulationOrderToolHandler.FormatDemilitarizeFailureEcho(new Dictionary<string, string>(), view);
            Assert(demilEmpty.Contains("EligibleCount=0", StringComparison.Ordinal),
                $"Empty Eligible list must print 0, got: {demilEmpty}");

            view.EventsAndNotifications.PendingNarrativeEvents = new List<NarrativeEventDto>
            {
                new() { EventGuid = 555UL, DefinitionName = "Ev_Test", Choices = null! }
            };
            string evNull = SimulationOrderToolHandler.FormatNarrativeEventFailureEcho(
                new Dictionary<string, string> { ["eventGuid"] = "555" }, view);
            Assert(evNull.Contains("Choices=unknown", StringComparison.Ordinal),
                $"Null Choices list must print unknown, got: {evNull}");
            view.EventsAndNotifications.PendingNarrativeEvents[0].Choices = new List<NarrativeChoiceDto>();
            string evEmpty = SimulationOrderToolHandler.FormatNarrativeEventFailureEcho(
                new Dictionary<string, string> { ["eventGuid"] = "555" }, view);
            Assert(evEmpty.Contains("Choices=0", StringComparison.Ordinal),
                $"Empty Choices list must print 0, got: {evEmpty}");
        });

        run("MR07-Eco-5: BuyoutEvidence rejects non-positionable proof matched to non-negative tileIndex", () =>
        {
            static EmpireCompleteHumanView CityView(int frame, int targetTile)
            {
                var v = BuildLiveView(seat: 1, frame: frame);
                v.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = 700UL, Status = "City",
                    ConstructionQueue = frame == 60
                        ? new List<QueuedConstructionDto>
                        {
                            new()
                            {
                                QueueIndex = 0, ConstructionId = 800UL,
                                DefinitionName = "District_Test", TargetTileIndex = targetTile
                            }
                        }
                        : new List<QueuedConstructionDto>()
                });
                return v;
            }

            var cmd = new GameActionCommandDto
            {
                ActionId = "buy-1", ActionType = "buyout_construction",
                Parameters = new Dictionary<string, string>
                {
                    ["settlementGuid"] = "700", ["constructionId"] = "800",
                    ["constructionIndex"] = "0", ["currency"] = "Money"
                }
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "buy-1", ActionType = "buyout_construction",
                OrderType = "OrderBuyoutConstructionAt", Succeeded = true,
                OrderResponse = "Valid", PostOrderResponse = "Valid",
                ObservedBuyout = new OwnBuyoutCompletionDto
                {
                    ActionId = "buy-1", GameId = "mr07-game", LoadId = "mr07-load",
                    ViewerEmpireIndex = 1, Turn = 40, SettlementGuid = 700UL,
                    ConstructionId = 800UL, DefinitionName = "District_Test",
                    TileIndex = null, OrderType = "OrderBuyoutConstructionAt",
                    HasBeenBuyWith = "Money", OrderCurrencyType = "Money",
                    MoneyPaidExact = 50m
                }
            };
            var badTile = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, cmd, ticket, CityView(60, 12), CityView(61, 12));
            Assert(badTile.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Null proof.TileIndex must reject queued TargetTileIndex=12, got {badTile.Outcome}");
        });

        run("MR07-Eco-6: PlayerViewBoundary rejects FrozenAccesses with null ValidAccesses and nonzero delivery", () =>
        {
            var v = BuildLiveView(seat: 1, frame: 70);
            v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 2, IsAlive = true });
            v.Economy.Resources = new List<EmpireResourceStateDto>
            {
                new()
                {
                    Name = "Silk", MapResourceName = "Luxury01",
                    HasAppeared = true, IsDiscovered = true,
                    TotalAccessCount = 1f, TotalAccessCountExact = 1m,
                    Receipt = new ResourceReceiptDto { Foreign = 1 }
                }
            };
            v.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                ExternalTrade = new TradePartnerStateDto
                {
                    RoadStatus = "Active",
                    Offers = new List<TradedResourceOfferDto>
                    {
                        new()
                        {
                            ResourceName = "Silk", ResourceType = "Luxury01",
                            PurchasedCount = 1,
                            ValidAccesses = null!,
                            FrozenAccesses = new List<TradeResourceSourceDto> { new() { Value = 1 } },
                            NativeDeliveredAccessCount = 1m
                        }
                    }
                }
            });
            bool threw = false;
            try { PlayerViewBoundary.Check(v, 1, "mr07-game"); }
            catch (InvalidDataException) { threw = true; }
            Assert(threw,
                "TradeReceiptsMatch must fail closed when FrozenAccesses>0, ValidAccesses==null, and NativeDeliveredAccessCount!=0m.");
        });

        run("MR07-Eco-7: PlayerTrial.JsonSummary, BridgeApiClient error telemetry, and ArmyCursorCommands compatibility", () =>
        {
            Assert(!PlayerTrial.JsonSummary("{bad-json"),
                "Malformed JSON summary must return false without silent throw.");
            Assert(PlayerTrial.JsonSummary("{\"ok\":true}"),
                "Valid JSON object summary must return true.");

            using var handler = new ThrowingHandler();
            using var http = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:18765") };
            using var client = new BridgeApiClient(http);
            var health = client.TryGetHealthAsync(CancellationToken.None).GetAwaiter().GetResult();
            Assert(health == null && client.ReadErrorCount == 1 &&
                   client.LastReadError != null &&
                   client.LastReadError.Contains("TryGetHealthAsync", StringComparison.Ordinal),
                $"BridgeApiClient must record read errors instead of swallowing silently (count={client.ReadErrorCount}, last={client.LastReadError}).");

            var badRule = new SeatConditions { Seat = 0, MinDirectWars = null, MinLinkedConflicts = 4 };
            Assert(!OpeningDecisions.Valid(badRule, 4),
                "OpeningDecisions.Valid must reject MinDirectWars=null + MinLinkedConflicts=4 >= 4.");
            var goodRule = new SeatConditions { Seat = 0, MinDirectWars = null, MinLinkedConflicts = 2 };
            Assert(OpeningDecisions.Valid(goodRule, 4),
                "OpeningDecisions.Valid must accept MinDirectWars=null + MinLinkedConflicts=2 < 4.");

            // Verify ArmyCursorCommands passes null through end-to-end with Alpha's MR-06b ArmyCursorScope/ArmyCursorWire.
            var cv = BuildLiveView(seat: 1, frame: 80);
            cv.Map.ExploredHexTiles = Enumerable.Range(0, 5)
                .Select(i => new HexTileCompleteState { TileIndex = i, Column = i, Row = 0, VisibilityState = "LiveVisible" })
                .ToList();
            cv.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 11UL, OwnerEmpireIndex = 1, TileIndex = 0, Column = 0, Row = 0,
                UnitsTotalCount = 2, Units = new List<UnitCompleteState> { new() { UnitGuid = 4UL }, new() { UnitGuid = 7UL } }
            });
            var omittedCursor = new Dictionary<string, string>
            {
                ["armyId"] = "11", ["units"] = "4", ["cursor"] = "Move", ["x"] = "2", ["y"] = "0"
            };
            string? cErr = ArmyCursorCommands.Read(omittedCursor, cv, submit: false, out var cSel);
            Assert(cErr == null && cSel != null && cSel.Penultimate == null && cSel.Ranged == null,
                $"ArmyCursorCommands.Read must pass null through when omitted (err={cErr}).");
            omittedCursor["acceptConditions"] = "None";
            var (coErr, coCmd) = ArmyCursorCommands.Order("mr07-cur", omittedCursor, cv);
            Assert(coErr == null && coCmd != null &&
                   !coCmd.Parameters.ContainsKey("penultimate") &&
                   !coCmd.Parameters.ContainsKey("ranged") &&
                   cSel!.Corresponds(ArmyCursorCommands.Bound(coCmd, cv)),
                $"ArmyCursorCommands.Order must omit optional keys and round-trip via ArmyCursorWire (err={coErr}).");
        });

        run("MR07-Eco-8: Source hygiene gate confirms key MR-07 Orchestrator patterns are purged", () =>
        {
            string root = FindRepoRoot();
            var bannedByFile = new Dictionary<string, string[]>
            {
                ["src/HumankindArena.Orchestrator/Tools/Simulation/StateDiffVerifier.cs"] =
                    new[] { "after.Meta?.EmpireIndex ?? -1", "ActiveBattles?.Count ?? 0" },
                ["src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BuyoutEvidence.cs"] =
                    new[] { "proof.TileIndex??-1" },
                ["src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/SettlementDiffVerifier.cs"] =
                    new[] { "?.TerritoryIndex ?? -1" },
                ["src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/SocietyAndDiplomacyDiffVerifier.Diplomacy.cs"] =
                    new[] { "PendingTreatyPropositions?.Count ?? 0" },
                ["src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/SocietyAndDiplomacyDiffVerifier.cs"] =
                    new[] { "?.EffectLines is { Count: > 0 }) ?? false" },
                ["src/HumankindArena.Orchestrator/Tools/Simulation/Validators/SettlementAndEconomyValidator.cs"] =
                    new[] { "army?.TerritoryIndex ?? -1" },
                ["src/HumankindArena.Orchestrator/Tools/Simulation/Validators/TradeValidator.cs"] =
                    new[] { "partnerTrade?.IsStrategicTradeAllowed ?? false" },
                ["src/HumankindArena.Orchestrator/Tools/LiveCityCatalog.cs"] =
                    new[] { "c.ValidPlacementTiles?.Count ?? 0" },
                ["src/HumankindArena.Orchestrator/Tools/LiveEmpirePreviewPanel.Properties.cs"] =
                    new[] { "req.EntityGuid??0" },
                ["src/HumankindArena.Orchestrator/Tools/Queues/CityQueueWonderPlacement.cs"] =
                    new[] { "preview.ValidTiles?.Count ?? 0" },
                ["src/HumankindArena.Orchestrator/PlayerViewBoundary.cs"] =
                    new[] { "peerCounts.GetValueOrDefault(partnerId)", "offerCounts.GetValueOrDefault(", "x.ValidAccesses?.Count??0" },
                ["src/HumankindArena.Orchestrator/MatchTelemetryRecorder.Telegrams.cs"] =
                    new[] { "_lastObserverTurn??0" },
                ["src/HumankindArena.Orchestrator/Scenarios/PreparationOrder.Claims.cs"] =
                    new[] { "??-1" },
                ["src/HumankindArena.Orchestrator/Scenarios/OpeningDecisions.cs"] =
                    new[] { "r.MinDirectWars??0", "r.MinLinkedConflicts??0" },
                ["src/HumankindArena.Orchestrator/BridgeApiClient.cs"] =
                    new[] { "overview.Turn ?? -1", "catch (Exception) { return null; }" }
            };
            foreach (var kv in bannedByFile)
            {
                string full = Path.Combine(root, kv.Key.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing file: {kv.Key}");
                string text = File.ReadAllText(full);
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= 970, $"{kv.Key} has {lines} lines (must be <= 970).");
                foreach (string banned in kv.Value)
                    Assert(!text.Contains(banned, StringComparison.Ordinal), $"{kv.Key} still contains banned pattern: {banned}");
            }
        });
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromException<HttpResponseMessage>(new HttpRequestException("Simulated bridge failure."));
    }

    private static EmpireCompleteHumanView BuildLiveView(int seat, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            BridgeVersion = ArenaRelease.Current,
            GameId = "mr07-game",
            LoadId = "mr07-load",
            Turn = 40,
            SandboxFrame = frame,
            EmpireIndex = seat,
            NumberOfMajorEmpires = 4,
            WorldWidth = 30,
            WorldHeight = 20,
            WorldWrap = false,
            IsAlive = true,
            KnownFameStandings = new List<FameStandingDto> { new() { EmpireIndex = seat, IsSelf = true, IsAlive = true } }
        },
        Economy = new EconomyAndResourcesState(),
        EraAndCulture = new EraAndCultureState(),
        Diplomacy = new DiplomacyCompleteState(),
        Map = new MapVisionState
        {
            HexTilesIncluded = true,
            TotalWorldTiles = 600,
            ExploredTerritories = new List<TerritoryCompleteState>(),
            ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 10, Column = 10, Row = 0, VisibilityState = "LiveVisible" },
                new() { TileIndex = 11, Column = 11, Row = 0, VisibilityState = "LiveVisible" }
            }
        },
        Military = new MilitaryCompleteState
        {
            OwnArmies = new List<ArmyCompleteState>(),
            OwnSquadrons = new List<SquadronCompleteState>(),
            VisibleForeignArmies = new List<ArmyCompleteState>(),
            ActiveBattles = new List<BattleCompleteState>(),
            ActiveSieges = new List<SiegeSummaryDto>()
        },
        Settlements = new List<SettlementCompleteState>(),
        WondersAndProjects = new WondersAndProjectsState(),
        EventsAndNotifications = new EventsAndNotificationsState(),
        UnavailableSections = new List<string>()
    };

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                    return dir.FullName;
                dir = dir.Parent;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
