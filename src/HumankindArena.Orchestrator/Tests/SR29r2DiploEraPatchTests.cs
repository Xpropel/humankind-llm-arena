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
    /// SR-29r2 Diplomacy / Battle-City Separation / Trade Conservation suite (diplo-era-eng):
    /// - SR29r2-DiploEra-1 (G12): Separate closed siege battle outcome from city ownership, status,
    ///   militia, and active siege state; link to a city strictly when an explicit native BattleGuid
    ///   match exists in LiveMapDatabase.GetSafeActiveSieges, stamped with SeatObsSeq and Snapshot frame.
    /// - SR29r2-DiploEra-2 (G17): TradeEvidence reports MoneyNet, upkeep deltas, and top concurrent
    ///   MoneyBreakdown component shifts without claiming upkeep savings equal net income, and omits
    ///   MoneyBreakdownShifts when either snapshot lacks breakdown rows.
    /// - SR29r2-DiploEra-3: Line caps (incl. MilitaryAndDiplomacyPanels.cs &lt;= 945L CRLF and
    ///   DemandResponses.cs &lt;= 400L LF), exact EOL, 0 BOM, 0 secrets, 0 *.py.
    /// </summary>
    public static class SR29r2DiploEraPatchTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR29r2-DiploEra-1 (G12): Closed siege aftermath separates battle result from city ownership/siege state", () =>
            {
                // (a) Unlinked siege defeat with surviving city 13614 in Settlements -> must NOT associate 13614.
                var unlinked = BuildBattleView(turn: 362, frame: 1589, seatObsSeq: 42);
                unlinked.Settlements.Add(new SettlementCompleteState { SettlementGuid = 13614, Name = "Burusa", Status = "City", MilitiaCount = 2 });
                unlinked.Military.RetainedBattleResults.Add(new RetainedBattleResult
                {
                    BattleGuid = 46531UL, NotificationId = 99, ObservedAtTurn = 361, ObservedAtFrame = 1571,
                    ViewerEmpireIndex = 0, GameId = "sr29r2-g", LoadId = "sr29r2-l", OwnGroupRole = "Defender",
                    VictoryType = "Extermination", GroupResult = "Defeat", NumberOfRounds = 3, WasSiege = true, WasAmbush = false, NumberOfOwnUnits = 4
                });
                string unlinkedDetail = EnginePanelInspector.InspectPanel(unlinked, "military", "battle:46531");
                Assert(unlinkedDetail.Contains("[Source=ArchivedAftermath; AckPin=not_pending_in_current_view]", StringComparison.Ordinal) &&
                       unlinkedDetail.Contains("[CityOutcome=unlinked_no_native_city_ref; CityControl=inspect_cities_panel; SiegeStage=separate; Owner/Occupier/Militia/OwnershipChange=unconfirmed_by_battle_report; SeatObsSeq=42; Snapshot=T362/F1589]", StringComparison.Ordinal) &&
                       !unlinkedDetail.Contains("13614", StringComparison.Ordinal),
                    "Unlinked siege battle must not invent a link to city 13614:\n" + unlinkedDetail);

                // (b) Explicit native SiegeSummaryDto matching BattleGuid -> links exact city with OwnershipChange caveat.
                unlinked.Military.ActiveSieges.Add(new SiegeSummaryDto
                {
                    BattleGuid = 46531UL, SiegeGuid = 700UL, SettlementGuid = 13614UL, SettlementName = "Burusa",
                    SiegeState = "Assault", BesiegerEmpireIndex = 1, DefenderEmpireIndex = 0, OriginalOwnerEmpireIndex = 0,
                    ViewerRole = "Defender", TileIndex = 100, Column = 10, Row = 1
                });
                string linkedDetail = EnginePanelInspector.InspectPanel(unlinked, "military", "battle:46531");
                Assert(linkedDetail.Contains("[LinkedCity=13614; SiegeStage=Assault; Besieger=E1; Owner=E0; OriginalOwner=E0; Status=City; Militia=2; OwnershipChange=not_proven_by_battle_report; SeatObsSeq=42; Snapshot=T362/F1589]", StringComparison.Ordinal),
                    "Explicit native SiegeSummaryDto link mismatch:\n" + linkedDetail);

                // (c) Live BattleAftermathNotificationData emits separation in both battle detail & military overview; non-siege omits it.
                var live = BuildBattleView(turn: 362, frame: 1592, seatObsSeq: 43);
                live.EventsAndNotifications.NotificationCount = 1;
                live.EventsAndNotifications.UnreadableNotificationCount = 0;
                live.EventsAndNotifications.NotificationsTruncated = false;
                live.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
                {
                    NotificationId = 105, ViewerEmpireIndex = 0, ObservedAtTurn = 362, FirstSeenTurn = 362, IsNewThisTurn = true,
                    Category = "BattleAftermath", DataType = "BattleAftermathNotificationData", Status = "None", Flags = "None",
                    Fields = new Dictionary<string, string>
                    {
                        ["BattleGUID"] = "46531", ["AttackerEmpireIndex"] = "1", ["DefenderEmpireIndex"] = "0",
                        ["DefenderResult"] = "Defeat", ["VictoryType"] = "Extermination", ["NumberOfRounds"] = "3",
                        ["WasSiege"] = "true", ["DefenderUnits"] = "4", ["DefenderDeadUnits"] = "4"
                    }
                });
                string liveDetail = EnginePanelInspector.InspectPanel(live, "military", "battle:46531");
                string liveOverview = EnginePanelInspector.InspectPanel(live, "military", null);
                Assert(liveDetail.Contains("[Source=LiveAftermathNotification; PinPending=False]", StringComparison.Ordinal) &&
                       liveDetail.Contains("[CityOutcome=unlinked_no_native_city_ref;", StringComparison.Ordinal) &&
                       liveDetail.Contains("SeatObsSeq=43; Snapshot=T362/F1592]", StringComparison.Ordinal) &&
                       liveOverview.Contains("[CityOutcome=unlinked_no_native_city_ref;", StringComparison.Ordinal),
                    "Live aftermath notification missing G12 separation:\n" + liveDetail);

                var fieldBattle = BuildBattleView(turn: 362, frame: 1600, seatObsSeq: 44);
                fieldBattle.Military.RetainedBattleResults.Add(new RetainedBattleResult
                {
                    BattleGuid = 9001UL, NotificationId = 106, ObservedAtTurn = 361, ObservedAtFrame = 1599,
                    ViewerEmpireIndex = 0, GameId = "sr29r2-g", LoadId = "sr29r2-l", OwnGroupRole = "Attacker",
                    VictoryType = "Attrition", GroupResult = "Victory", NumberOfRounds = 2, WasSiege = false, WasAmbush = false, NumberOfOwnUnits = 3
                });
                string fieldDetail = EnginePanelInspector.InspectPanel(fieldBattle, "military", "battle:9001");
                Assert(!fieldDetail.Contains("[CityOutcome=", StringComparison.Ordinal) &&
                       !fieldDetail.Contains("[LinkedCity=", StringComparison.Ordinal),
                    "Non-siege battle must omit siege/city separation tag:\n" + fieldDetail);
            });

            run("SR29r2-DiploEra-2 (G17): TradeEvidence surfaces upkeep, MoneyNet, and top concurrent MoneyBreakdown shifts", () =>
            {
                var before = BuildTradeView(frame: 483, purchased: 5, totalAccess: 51, moneyNet: -4.492m, totalUpkeep: 125.012m, linkUpkeep: 125.012m);
                var after = BuildTradeView(frame: 498, purchased: 0, totalAccess: 46, moneyNet: 60.475m, totalUpkeep: 31.47m, linkUpkeep: 31.47m);
                before.Economy.MoneyBreakdown = new List<PropertyBreakdownLineDto>
                {
                    new() { Label = "Settlement", BaseValue = "Add/Settlement", GainExact = 295.52m },
                    new() { Label = "Tag_Empire_Major", BaseValue = "Add/MajorEmpire", GainExact = -175.0m },
                    new() { Label = "Tag_Empire_Major", BaseValue = "Sub/MajorEmpire", GainExact = -125.012m }
                };
                after.Economy.MoneyBreakdown = new List<PropertyBreakdownLineDto>
                {
                    new() { Label = "Settlement", BaseValue = "Add/Settlement", GainExact = 257.72m },
                    new() { Label = "Tag_Empire_Major", BaseValue = "Add/MajorEmpire", GainExact = -175.0m },
                    new() { Label = "Tag_Empire_Major", BaseValue = "Sub/MajorEmpire", GainExact = -31.47m },
                    new() { Label = "Effect_ArtificialWonder_Era3_GreatZimbabwe", BaseValue = "Percent/District", GainExact = 9.225m }
                };
                var cmd = SimulationOrderToolHandler.TranslateToBridgeCommand(
                    "sr29r2-t1", "trade_buy",
                    new Dictionary<string, string> { ["empireId"] = "2", ["op"] = "reduce", ["resource"] = "Resource02", ["count"] = "0" },
                    before).Cmd!;
                var ticket = new GameActionResultDto
                {
                    ActionId = "sr29r2-t1", ActionType = "trade_resource", Succeeded = true,
                    OrderType = "OrderSetTradeResourceAccessCount", OrderResponse = "Valid", PostOrderResponse = "Valid"
                };
                var res = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, after);
                Assert(res.Outcome == OrderOutcomeKind.Applied &&
                       res.Feedback.Contains("MoneyNet=-4.492 -> +60.475/t", StringComparison.Ordinal) &&
                       res.Feedback.Contains("PartnerLinkUpkeep(E2)=-125.012 -> -31.47/t", StringComparison.Ordinal) &&
                       res.Feedback.Contains("EmpireTotalTradeUpkeep=-125.012 -> -31.47/t", StringComparison.Ordinal) &&
                       res.Feedback.Contains("MoneyBreakdownShifts=[Tag_Empire_Major/Sub/MajorEmpire -125.012->-31.47 (+93.542); Settlement/Add/Settlement 295.52->257.72 (-37.8); Effect_ArtificialWonder_Era3_GreatZimbabwe/Percent/District 0->9.225 (+9.225)]", StringComparison.Ordinal) &&
                       res.Feedback.Contains("not guaranteed order savings", StringComparison.Ordinal),
                    $"TradeEvidence G17 breakdown mismatch: {res.Outcome} | {res.Feedback}");

                // Missing MoneyBreakdown on one side omits MoneyBreakdownShifts (never fabricates 0 -> after).
                before.Economy.MoneyBreakdown.Clear();
                var resPartial = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, after);
                Assert(resPartial.Outcome == OrderOutcomeKind.Applied &&
                       !resPartial.Feedback.Contains("MoneyBreakdownShifts=", StringComparison.Ordinal),
                    "Partial MoneyBreakdown must omit MoneyBreakdownShifts: " + resPartial.Feedback);
            });

            run("SR29r2-DiploEra-3: Line caps, exact EOL, zero BOM, zero secrets, and zero Python files", () =>
            {
                string root = FindRepoRoot();
                var checks = new[]
                {
                    ("src/HumankindArena.CliHost/Panels/RetainedBattleResults.cs", 200, false),
                    ("src/HumankindArena.CliHost/Panels/BattleTurnPanel.cs", 970, false),
                    ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs", 945, true),
                    ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/TradeEvidence.cs", 250, false),
                    ("src/HumankindArena.CliHost/Panels/DemandResponses.cs", 400, false),
                    ("src/HumankindArena.Orchestrator/Tests/SR29r2DiploEraPatchTests.cs", 250, false)
                };
                string secretPrefix = "sk-" + "st-";
                foreach (var (relPath, maxLines, expectCrlf) in checks)
                {
                    string full = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                    byte[] raw = File.ReadAllBytes(full);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), $"{relPath} must have 0 BOM.");
                    string text = Utf8NoBom.GetString(raw);
                    Assert(!text.Contains(secretPrefix, StringComparison.Ordinal), $"{relPath} contains forbidden secret prefix.");
                    int crlf = text.Split("\r\n").Length - 1;
                    int lf = text.Split('\n').Length - 1;
                    Assert(expectCrlf ? crlf == lf && lf > 0 : crlf == 0, $"{relPath} EOL mismatch (crlf={crlf}, lf={lf}).");
                    Assert(lf <= maxLines, $"{relPath} has {lf} lines (cap {maxLines}).");
                }
                Assert(Directory.EnumerateFiles(root, "*.py", SearchOption.AllDirectories)
                    .All(p => p.Contains(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar, StringComparison.Ordinal)),
                    "Zero *.py files permitted in repo.");
            });
        }

        private static EmpireCompleteHumanView BuildBattleView(int turn, int frame, long seatObsSeq) => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20", GameId = "sr29r2-g", LoadId = "sr29r2-l", EmpireIndex = 0,
                Turn = turn, SandboxFrame = frame, SeatObservationSequence = seatObsSeq, NumberOfMajorEmpires = 4, IsAlive = true,
                KnownFameStandings = new List<FameStandingDto> { new() { EmpireIndex = 0, IsSelf = true, IsAlive = true }, new() { EmpireIndex = 1, IsAlive = true } }
            },
            UnavailableSections = new List<string>(),
            Settlements = new List<SettlementCompleteState>(),
            Military = new MilitaryCompleteState(),
            EventsAndNotifications = new EventsAndNotificationsState(),
            Diplomacy = new DiplomacyCompleteState { MajorRelations = new List<MajorDiplomaticRelationDto> { new() { OtherEmpireIndex = 1, OtherIsAlive = true, DiplomaticState = "War", IsAtWar = true } } }
        };

        private static EmpireCompleteHumanView BuildTradeView(int frame, int purchased, int totalAccess, decimal moneyNet, decimal totalUpkeep, decimal linkUpkeep) => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20", GameId = "sr29r2-t", LoadId = "sr29r2-l", EmpireIndex = 1,
                Turn = 357, SandboxFrame = frame, NumberOfMajorEmpires = 4, IsAlive = true,
                KnownFameStandings = new List<FameStandingDto> { new() { EmpireIndex = 1, IsSelf = true, IsAlive = true }, new() { EmpireIndex = 2, IsAlive = true } }
            },
            UnavailableSections = new List<string>(),
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 500f, MoneyStockExact = 500m, MoneyNet = (float)moneyNet, MoneyNetExact = moneyNet,
                TradeUpkeep = (float)totalUpkeep, TradeUpkeepExact = totalUpkeep,
                Resources = new List<EmpireResourceStateDto>
                {
                    new() { Name = "Strategic02", MapResourceName = "Resource02", IsStrategic = true, IsDiscovered = true, HasAppeared = true, HaveGodAccess = false, TotalAccessCount = totalAccess, TotalAccessCountExact = totalAccess }
                }
            },
            Diplomacy = new DiplomacyCompleteState
            {
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new()
                    {
                        OtherEmpireIndex = 2, OtherIsAlive = true, DiplomaticState = "Peace",
                        ExternalTrade = new TradePartnerStateDto
                        {
                            TradeFailureFlags = "None", IsStrategicTradeAllowed = true, StrategicCatalogVisible = true,
                            CurrentUpkeep = (float)linkUpkeep, CurrentUpkeepExact = linkUpkeep,
                            Offers = new List<TradedResourceOfferDto>
                            {
                                new()
                                {
                                    ResourceName = "Strategic02", ResourceType = "Resource02", IsStrategic = true,
                                    PurchasedCount = purchased, AvailableCount = 6, AffordableCount = 2,
                                    IncreaseTradeFailures = "None", DecreaseTradeFailures = "None", MoneyCostExact = 88m,
                                    ValidAccesses = new List<TradeResourceSourceDto> { new() { Value = purchased } },
                                    FrozenAccesses = new List<TradeResourceSourceDto>()
                                }
                            }
                        }
                    }
                }
            }
        };

        private static string FindRepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "docs", "RouteProofMatrix-411.csv"))) return dir;
                dir = Path.GetDirectoryName(dir) ?? string.Empty;
            }
            throw new DirectoryNotFoundException("Could not locate repo root containing docs/RouteProofMatrix-411.csv.");
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
