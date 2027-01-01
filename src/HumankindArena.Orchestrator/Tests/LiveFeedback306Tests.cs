using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

internal static class LiveFeedback306Tests
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static EmpireCompleteHumanView BuildSettlementView(string status, ulong guid = 11262UL)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new()
            {
                GameId = "g-306",
                LoadId = "l-306",
                BridgeVersion = ArenaRelease.Current,
                EmpireIndex = 3,
                EmpireGuid = 7306UL,
                Turn = 101,
                SandboxFrame = 920,
                IsAlive = true,
                WorldSeed = null,
                WorldWidth = 20,
                WorldHeight = 12,
                NumberOfMajorEmpires = 4,
                SeatObservationSequence = 40,
                CapturedAtUtc = DateTimeOffset.UnixEpoch.AddMinutes(306)
            },
            UnavailableSections = [],
            Economy = new()
            {
                FixedPointScale = 1000,
                MoneyStock = 5000f,
                MoneyStockExact = 5000m,
                InfluenceStock = 3000f,
                InfluenceStockExact = 3000m
            },
            Settlements =
            [
                new()
                {
                    SettlementGuid = guid,
                    Name = "NewOutpost",
                    Status = status,
                    IsAbleToProduce = true,
                    ObservedConstructionQueueLength = 1,
                    ConstructionQueue =
                    [
                        new()
                        {
                            QueueIndex = 0,
                            ConstructionId = 9001UL,
                            DefinitionName = "Instantiate_Extension_Camp_CampCenter",
                            LocalizedName = "Outpost",
                            TargetTileIndex = 42,
                            TargetColumn = 2,
                            TargetRow = 2,
                            BuyoutMoneyExact = 250m,
                            BuyoutMoneyCost = 250f,
                            Presentation = new()
                            {
                                MoneyAllowed = false,
                                InfluenceAllowed = false,
                                FailureFlags = "None"
                            }
                        }
                    ],
                    AvailableConstructions = []
                }
            ]
        };
    }

    private static EmpireCompleteHumanView BuildTradeView(
        int frame,
        string roadStatus,
        string tradeFlags,
        int purchased,
        int affordable,
        decimal moneyStock,
        decimal moneyNet,
        decimal linkUpkeep,
        decimal totalTradeUpkeep,
        decimal delivered,
        bool frozen,
        string incFlags,
        string decFlags)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new()
            {
                GameId = "g-306",
                LoadId = "l-306",
                BridgeVersion = ArenaRelease.Current,
                EmpireIndex = 1,
                EmpireGuid = 8306UL,
                Turn = 102,
                SandboxFrame = frame,
                IsAlive = true,
                WorldSeed = null,
                WorldWidth = 20,
                WorldHeight = 12,
                NumberOfMajorEmpires = 4,
                SeatObservationSequence = frame,
                CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(frame),
                KnownFameStandings =
                [
                    new() { EmpireIndex = 1, IsSelf = true },
                    new() { EmpireIndex = 2 }
                ]
            },
            UnavailableSections = [],
            Economy = new()
            {
                FixedPointScale = 1000,
                MoneyStock = (float)moneyStock,
                MoneyStockExact = moneyStock,
                MoneyNet = (float)moneyNet,
                MoneyNetExact = moneyNet,
                TradeUpkeep = (float)totalTradeUpkeep,
                TradeUpkeepExact = totalTradeUpkeep,
                Resources =
                [
                    new()
                    {
                        Name = "Luxury11",
                        MapResourceName = "Resource11",
                        LocalizedName = "Salt",
                        IsStrategic = false,
                        HasAppeared = true,
                        IsDiscovered = true,
                        HaveGodAccess = false,
                        TotalAccessCount = (float)delivered,
                        TotalAccessCountExact = delivered
                    }
                ]
            },
            Diplomacy = new()
            {
                MajorRelations =
                [
                    new()
                    {
                        OtherEmpireIndex = 2,
                        OtherEmpireName = "Peer",
                        OtherIsAlive = true,
                        IsFullyKnown = true,
                        DiplomaticState = "Peace",
                        ViewerAccess = new() { ViewerEmpireIndex = 1, PartnerEmpireIndex = 2 },
                        ExternalTrade = new()
                        {
                            RoadStatus = roadStatus,
                            TradeFailureFlags = tradeFlags,
                            IsLuxuryTradeAllowed = true,
                            IsStrategicTradeAllowed = true,
                            LuxuryCatalogVisible = true,
                            CurrentUpkeep = (float)linkUpkeep,
                            CurrentUpkeepExact = linkUpkeep,
                            BaseUpkeep = (float)linkUpkeep,
                            BaseUpkeepExact = linkUpkeep,
                            IncreaseResourceUpkeep = 23.68f,
                            IncreaseResourceUpkeepExact = 23.68m,
                            Offers =
                            [
                                new()
                                {
                                    ResourceType = "Resource11",
                                    ResourceName = "Luxury11",
                                    LocalizedName = "Salt",
                                    IsStrategic = false,
                                    AvailableCount = 5,
                                    PurchasedCount = purchased,
                                    AffordableCount = affordable,
                                    MoneyCost = 16f,
                                    MoneyCostExact = 16m,
                                    IsSharedExchange = false,
                                    ExchangeRoadStatus = roadStatus,
                                    NativeDeliveredAccessCount = delivered,
                                    ValidAccesses = delivered > 0m ? [new() { Value = (int)delivered }] : [],
                                    FrozenAccesses = frozen ? [new() { Value = purchased }] : [],
                                    IncreaseTradeFailures = incFlags,
                                    DecreaseTradeFailures = decFlags
                                }
                            ]
                        }
                    }
                ]
            }
        };
    }

    public static void Register(Action<string, Action> run)
    {
        run("R306 1: DecisionBuyout returns CannotBuyoutOutpost on BeingSettled while preserving Camp-to-City drift BuyoutRowChanged", () =>
        {
            var spec = TurnToolCatalog.AllSpecs["city_buyout"];
            var settling = BuildSettlementView("BeingSettled");
            var decision = EditableQueueToolHandler.DecisionQueues.Capture(settling);
            foreach (string mode in new[] { "money", "influence", "pop" })
            {
                var args = new Dictionary<string, string>
                {
                    ["cityId"] = "11262",
                    ["mode"] = mode,
                    ["index"] = "0"
                };
                var outcome = decision.CheckBuyout("r306-bs-" + mode, spec, args, settling);
                Check(outcome is { Succeeded: false, ErrorCode: "CannotBuyoutOutpost" } &&
                      outcome.Feedback.Contains("status BeingSettled", StringComparison.Ordinal) &&
                      !outcome.Feedback.Contains("BuyoutRowChanged", StringComparison.Ordinal),
                    $"BeingSettled mode={mode} should return CannotBuyoutOutpost, got: {outcome?.ErrorCode} | {outcome?.Feedback}");
            }

            var camp = BuildSettlementView("Camp");
            var campDecision = EditableQueueToolHandler.DecisionQueues.Capture(camp);
            camp.Settlements[0].Status = "City";
            camp.Meta.SandboxFrame++;
            var drifted = campDecision.CheckBuyout("r306-drift", spec,
                new Dictionary<string, string> { ["cityId"] = "11262", ["mode"] = "influence", ["index"] = "0" }, camp);
            Check(drifted is { Succeeded: false, ErrorCode: "BuyoutRowChanged" },
                $"Camp->City mid-turn drift must preserve BuyoutRowChanged, got: {drifted?.ErrorCode}");
        });

        run("R306 2: DirectPurchase on BeingSettled preserves PurchaseSelection while explaining outpost creation in progress", () =>
        {
            var settling = BuildSettlementView("BeingSettled");
            var (errSettling, cmdSettling) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "r306-dp-bs", "city_buyout",
                new Dictionary<string, string>
                {
                    ["cityId"] = "11262",
                    ["available"] = "true",
                    ["item"] = "Instantiate_Extension_Camp_CampCenter",
                    ["mode"] = "money"
                }, settling);
            Check(cmdSettling == null && errSettling != null &&
                  errSettling.Contains("ERROR [PurchaseSelection]", StringComparison.Ordinal) &&
                  errSettling.Contains("No exact match observed in the current direct purchase catalog.", StringComparison.Ordinal) &&
                  errSettling.Contains("Settlement status is BeingSettled", StringComparison.Ordinal),
                $"BeingSettled DirectPurchase message mismatch: {errSettling}");

            var city = BuildSettlementView("City");
            var (errCity, cmdCity) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "r306-dp-city", "city_buyout",
                new Dictionary<string, string>
                {
                    ["cityId"] = "11262",
                    ["available"] = "true",
                    ["item"] = "Unknown_Building",
                    ["mode"] = "money"
                }, city);
            Check(cmdCity == null && errCity != null &&
                  errCity.Contains("ERROR [PurchaseSelection]", StringComparison.Ordinal) &&
                  errCity.Contains("No exact match observed in the current direct purchase catalog.", StringComparison.Ordinal) &&
                  !errCity.Contains("BeingSettled", StringComparison.Ordinal),
                $"City DirectPurchase should not mention BeingSettled: {errCity}");
        });

        run("R306 3: TradeNetworkPanel discloses Road=Destroyed/Suspended caution after Link upkeep while keeping BuyerPage layout", () =>
        {
            foreach (string road in new[] { "Destroyed", "Suspended" })
            {
                var v = BuildTradeView(1445, road, "None", 0, 5, 1000m, 100m, 0m, 0m, 0m, false, "None", "InvalidAmountSelected");
                string panel = EnginePanelInspector.InspectPanel(v, "trade", "2");
                var lines = panel.Replace("\r", "").Split('\n');
                int headIdx = Array.FindIndex(lines, l => l.StartsWith("#### E2 | Road=" + road, StringComparison.Ordinal));
                Check(headIdx >= 0 && headIdx + 2 < lines.Length, $"Missing partner heading for Road={road}:\n{panel}");
                Check(panel.Contains("`Buy=None` = no failure flag blocking purchase", StringComparison.Ordinal),
                    $"Legend Buy=None anchor missing for Road={road}");
                Check(lines[headIdx + 1].StartsWith("- Link upkeep |", StringComparison.Ordinal),
                    $"Link upkeep must immediately follow partner heading for Road={road}, got: {lines[headIdx + 1]}");
                Check(lines[headIdx + 2].StartsWith($"- Road caution | Active link status is {road}:", StringComparison.Ordinal) &&
                      lines[headIdx + 2].Contains("TradeLinkSuspended", StringComparison.Ordinal),
                    $"Expected Road caution at headIdx+2 for Road={road}, got: {lines[headIdx + 2]}");
            }

            var active = BuildTradeView(1445, "Active", "None", 0, 5, 1000m, 100m, 0m, 0m, 0m, false, "None", "InvalidAmountSelected");
            string activePanel = EnginePanelInspector.InspectPanel(active, "trade", "2");
            Check(!activePanel.Contains("- Road caution |", StringComparison.Ordinal),
                $"Active road must not emit Road caution:\n{activePanel}");
        });

        run("R306 4: TradeEvidence appends frozen-road lock note on Destroyed->Suspended purchase while keeping Active receipts unchanged", () =>
        {
            var beforeBroken = BuildTradeView(1445, "Destroyed", "None", 0, 5, 1000m, 100m, 0m, 0m, 0m, false, "None", "InvalidAmountSelected");
            var afterBroken = BuildTradeView(1451, "Suspended", "TradeLinkSuspended", 5, 0, 920m, 76.32m, 23.68m, 23.68m, 0m, true, "TradeLinkSuspended", "TradeLinkSuspended");
            var brokenCmd = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "r306-tr-broken", "trade_buy",
                new Dictionary<string, string> { ["empireId"] = "2", ["op"] = "buy", ["resource"] = "Resource11", ["count"] = "5" },
                beforeBroken).Cmd;
            Check(brokenCmd != null, "Failed to translate broken-road trade_buy.");
            var ticketBroken = new GameActionResultDto
            {
                ActionId = "r306-tr-broken",
                ActionType = "trade_resource",
                OrderType = "OrderSetTradeResourceAccessCount",
                Succeeded = true,
                OrderResponse = "Valid",
                PostOrderResponse = "Valid",
                PostOrderResponseValue = 1
            };
            var brokenRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, brokenCmd!, ticketBroken, beforeBroken, afterBroken);
            Check(brokenRes.Outcome == OrderOutcomeKind.Applied &&
                  brokenRes.Feedback.Contains("Note: Partner road is Suspended (TradeLinkSuspended)", StringComparison.Ordinal) &&
                  brokenRes.Feedback.Contains("frozen at 0 delivered access", StringComparison.Ordinal),
                $"Broken-road TradeEvidence missing frozen note: {brokenRes.Outcome} | {brokenRes.Feedback}");

            var beforeOk = BuildTradeView(1445, "Active", "None", 0, 5, 1000m, 100m, 0m, 0m, 0m, false, "None", "InvalidAmountSelected");
            var afterOk = BuildTradeView(1451, "Active", "None", 5, 0, 920m, 76.32m, 23.68m, 23.68m, 5m, false, "None", "None");
            var okCmd = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "r306-tr-ok", "trade_buy",
                new Dictionary<string, string> { ["empireId"] = "2", ["op"] = "buy", ["resource"] = "Resource11", ["count"] = "5" },
                beforeOk).Cmd;
            Check(okCmd != null, "Failed to translate active-road trade_buy.");
            var ticketOk = new GameActionResultDto
            {
                ActionId = "r306-tr-ok",
                ActionType = "trade_resource",
                OrderType = "OrderSetTradeResourceAccessCount",
                Succeeded = true,
                OrderResponse = "Valid",
                PostOrderResponse = "Valid",
                PostOrderResponseValue = 1
            };
            var okRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, okCmd!, ticketOk, beforeOk, afterOk);
            Check(okRes.Outcome == OrderOutcomeKind.Applied &&
                  !okRes.Feedback.Contains("Note: Partner road is", StringComparison.Ordinal),
                $"Active-road TradeEvidence should remain clean: {okRes.Outcome} | {okRes.Feedback}");
        });
    }
}
