using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 27 Track 3 (Orchestrator IL-Verified Fixes + WebDashboard CSP/XSS/WatchLive +
/// OverlayHud Interlocked/ReparsePoint/Font + Observer + ScenarioBank + PlayerDataAudit)
/// deterministic offline unit tests.
/// </summary>
public static class Round27OrchestratorAndPlatform20Tests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(Round27OrchestratorAndPlatform20Tests).Assembly.Location) ?? string.Empty,
            Directory.GetCurrentDirectory()
        })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "manuals")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static string ReadRepo(string relPath) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar)));

    private static Assembly LoadSiblingAssembly(string projectDir, string tfm, string dllName)
    {
        string repo = FindRepoRoot();
        string rel = Path.Combine(repo, "src", projectDir, "bin", "Release", tfm, dllName);
        if (File.Exists(rel)) return Assembly.LoadFrom(rel);
        string dbg = Path.Combine(repo, "src", projectDir, "bin", "Debug", tfm, dllName);
        if (File.Exists(dbg)) return Assembly.LoadFrom(dbg);
        throw new FileNotFoundException($"{dllName} not built; run dotnet build first.");
    }

    private static EmpireCompleteHumanView BuildView(
        int seat = 1, int turn = 40, int frame = 500, string? version = null, int width = 10, int height = 10)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new()
            {
                EmpireIndex = seat, Turn = turn, IsAlive = true, IsReady = false,
                NumberOfMajorEmpires = 4, GameId = "r27-game", LoadId = "r27-load",
                BridgeVersion = version ?? ArenaRelease.Current, SandboxFrame = frame,
                WorldWidth = width, WorldHeight = height, WorldWrap = true,
                KnownFameStandings = Enumerable.Range(0, 4).Select(i => new FameStandingDto
                {
                    EmpireIndex = i, IsSelf = i == seat, IsAlive = true, EmpireName = $"Empire{i}", Rank = i + 1
                }).ToList()
            },
            Economy = new()
            {
                MoneyStock = 1200f, MoneyStockExact = 1200m,
                InfluenceStock = 800f, InfluenceStockExact = 800m,
                MoneyNet = 20f, InfluenceNet = 15f, ResearchNet = 30f, Stability = 85f
            }
        };
        v.Map.HexTilesIncluded = true;
        return v;
    }

    private static GameActionCommandDto Cmd(string actionType, Dictionary<string, string>? p = null, string id = "r27-1") =>
        new() { ActionId = id, ActionType = actionType, Parameters = p ?? new() };

    private static GameActionResultDto OkTicket(
        string actionType, string orderType = "", string actionId = "r27-1") => new()
    {
        ActionId = actionId, ActionType = actionType, Succeeded = true,
        OrderType = orderType, OrderResponse = "Valid", PostOrderResponse = "Valid"
    };

    public static void Register(Action<string, Action> run)
    {
        // R27-1 (B-P1-1): Next-frame retry coverage for all 11 omitted orders + three-state same-frame guard
        run("R27-1 (B-P1-1): Next-frame retry includes 11 omitted orders & StateDiffVerifier same-frame Valid never yields Failed", () =>
        {
            string[] addedOrders =
            {
                "set_assignment_policy", "activate_civic", "cancel_civic", "unclaim_wonder",
                "adjust_workplace_population", "invest_resource_deposit", "toggle_auto_explore",
                "start_civic_vote", "vote_congress", "grievance_action"
            };
            foreach (string op in addedOrders)
            {
                Assert(SimulationOrderToolHandler.IsNextFrameOrder(op, OkTicket(op)),
                    $"Expected IsNextFrameOrder(\"{op}\") == true.");
            }
            // disband_air_units enters next-frame retry only when ObservedDisband == null
            var airNoReceipt = OkTicket("disband_air_units", "OrderDisbandUnits");
            var airWithReceipt = OkTicket("disband_air_units", "OrderDisbandUnits");
            airWithReceipt.ObservedDisband = new OwnDisbandReceiptDto { SquadronGuid = 700UL };
            Assert(SimulationOrderToolHandler.IsNextFrameOrder("disband_air_units", airNoReceipt),
                "disband_air_units without ObservedDisband must enter next-frame retry.");
            Assert(!SimulationOrderToolHandler.IsNextFrameOrder("disband_air_units", airWithReceipt),
                "disband_air_units with ObservedDisband must stay on waitForEvidence path.");

            // Three-state same-frame guard for set_assignment_policy, activate_civic, cancel_civic
            EmpireCompleteHumanView MakeCityPolicyView(int frame, string policy)
            {
                var v = BuildView(seat: 1, turn: 40, frame: frame);
                v.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = 4990UL, Name = "Cap", Status = "City", Population = 10f, PopulationLimit = 12f,
                    PopulationAssignmentPolicyName = policy, AssignmentPolicyName = policy,
                    Workplaces = new()
                    {
                        new() { WorkplaceType = "Food", AssignedPopulation = 4, MaxSlots = 4 },
                        new() { WorkplaceType = "Industry", AssignedPopulation = 6, MaxSlots = 6 }
                    }
                });
                return v;
            }
            var polCmd = Cmd("set_assignment_policy", new() { ["settlementGuid"] = "4990", ["policyName"] = "Policy_Food" });
            var sameFramePol = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, polCmd, OkTicket("set_assignment_policy"), MakeCityPolicyView(500, "Policy_Balanced"), MakeCityPolicyView(500, "Policy_Balanced"));
            Assert(sameFramePol.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Same-frame Valid set_assignment_policy must return PendingOrUnverified, got {sameFramePol.Outcome}.");
            var nextFrameNoOpPol = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, polCmd, OkTicket("set_assignment_policy"), MakeCityPolicyView(500, "Policy_Balanced"), MakeCityPolicyView(501, "Policy_Balanced"));
            Assert(nextFrameNoOpPol.Outcome == OrderOutcomeKind.Failed,
                $"Newer-frame unchanged set_assignment_policy must still return Failed, got {nextFrameNoOpPol.Outcome}.");
            var rejectedPol = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, polCmd, new GameActionResultDto { ActionId = "r27-1", ActionType = "set_assignment_policy", Succeeded = false, OrderResponse = "Invalid" },
                MakeCityPolicyView(500, "Policy_Balanced"), MakeCityPolicyView(500, "Policy_Balanced"));
            Assert(rejectedPol.Outcome == OrderOutcomeKind.Failed,
                $"Rejected set_assignment_policy must return Failed, got {rejectedPol.Outcome}.");

            EmpireCompleteHumanView MakeCivicView(int frame, bool enacted)
            {
                var v = BuildView(seat: 1, turn: 40, frame: frame);
                v.CultureAndCivics.Civics.Add(new CivicStateDto
                {
                    DefinitionName = "Civics_Society01", Status = enacted ? "Enacted" : "Available",
                    ActiveChoiceName = enacted ? "Civics_Society01_Choice01" : "",
                    Choices = new() { new() { ChoiceIndex = 0, Name = "Civics_Society01_Choice01" } }
                });
                return v;
            }
            var enactCmd = Cmd("activate_civic", new() { ["civicName"] = "Civics_Society01", ["choiceIndex"] = "0" });
            var sameFrameEnact = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, enactCmd, OkTicket("activate_civic", "OrderEnactCivic"), MakeCivicView(500, false), MakeCivicView(500, false));
            Assert(sameFrameEnact.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Same-frame Valid activate_civic must return PendingOrUnverified, got {sameFrameEnact.Outcome}.");
            var nextFrameEnactFail = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, enactCmd, OkTicket("activate_civic", "OrderEnactCivic"), MakeCivicView(500, false), MakeCivicView(501, false));
            Assert(nextFrameEnactFail.Outcome == OrderOutcomeKind.Failed,
                $"Newer-frame un-enacted activate_civic must return Failed, got {nextFrameEnactFail.Outcome}.");

            var repealCmd = Cmd("cancel_civic", new() { ["civicName"] = "Civics_Society01" });
            var sameFrameRepeal = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, repealCmd, OkTicket("cancel_civic"), MakeCivicView(500, true), MakeCivicView(500, true));
            Assert(sameFrameRepeal.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Same-frame Valid cancel_civic must return PendingOrUnverified, got {sameFrameRepeal.Outcome}.");
            var nextFrameRepealOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, repealCmd, OkTicket("cancel_civic"), MakeCivicView(500, true), MakeCivicView(501, false));
            Assert(nextFrameRepealOk.Outcome == OrderOutcomeKind.Applied,
                $"Newer-frame repealed cancel_civic must return Applied, got {nextFrameRepealOk.Outcome}.");
        });

        // R27-2 (B-P1-2): map_ping(Allies) zero-alliance preflight returns NoAlliesForPing
        run("R27-2 (B-P1-2): map_ping(Allies) blocks zero-alliance & dead-alliance with NoAlliesForPing and allows living ally", () =>
        {
            EmpireCompleteHumanView MakePingView(string? relState, bool? otherAlive)
            {
                var v = BuildView(seat: 1, turn: 20, frame: 300, width: 8, height: 5);
                v.Meta.KnownFameStandings = new()
                {
                    new FameStandingDto { EmpireIndex = 1, IsSelf = true, IsAlive = true, EmpireName = "Empire1", Rank = 1 }
                };
                if (relState != null)
                {
                    v.Meta.KnownFameStandings.Add(new FameStandingDto
                    {
                        EmpireIndex = 2, IsSelf = false, IsAlive = otherAlive == true, EmpireName = "Empire2", Rank = 2
                    });
                    v.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
                    {
                        OtherEmpireIndex = 2, OtherIsAlive = otherAlive, DiplomaticState = relState
                    });
                }
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 1, Column = 1, Row = 0, TerritoryIndex = 3, VisibilityState = "LiveVisible" });
                v.Map.MapPings = new()
                {
                    ViewerEmpireIndex = 1, GameId = v.Meta.GameId, LoadId = v.Meta.LoadId, Turn = 20, Frame = 300,
                    Contents = new() { "Defense", "Desire" }, TargetFilters = new() { "AllMajorEmpires", "Allies", "TileOwner" },
                    Items = new()
                };
                return v;
            }
            var args = new Dictionary<string, string> { ["op"] = "create", ["x"] = "1", ["y"] = "0", ["content"] = "Desire", ["targetFilter"] = "Allies" };

            var (warErr, warCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("p1", "map_ping", args, MakePingView("War", true));
            Assert(warCmd == null && warErr != null && warErr.Contains("ERROR [NoAlliesForPing]:", StringComparison.Ordinal),
                $"War-only relation must return NoAlliesForPing, got: {warErr}");

            var (peaceErr, peaceCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("p2", "map_ping", args, MakePingView("Peace", true));
            Assert(peaceCmd == null && peaceErr != null && peaceErr.Contains("ERROR [NoAlliesForPing]:", StringComparison.Ordinal),
                $"Peace-only relation must return NoAlliesForPing, got: {peaceErr}");

            var (deadAllyErr, deadAllyCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("p3", "map_ping", args, MakePingView("Alliance", false));
            Assert(deadAllyCmd == null && deadAllyErr != null && deadAllyErr.Contains("ERROR [NoAlliesForPing]:", StringComparison.Ordinal),
                $"Dead Alliance partner must return NoAlliesForPing, got: {deadAllyErr}");

            var (aliveAllyErr, aliveAllyCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("p4", "map_ping", args, MakePingView("Alliance", true));
            Assert(aliveAllyErr == null && aliveAllyCmd != null && aliveAllyCmd.ActionType == "create_map_ping",
                $"Living Alliance partner must allow Allies map ping, got error: {aliveAllyErr}");
        });

        // R27-3 (B-P1-3): TradeEvidence buyAllCategory keyed join allows cleared zero-supply license
        run("R27-3 (B-P1-3): TradeEvidence buyAllCategory matches by ResourceType and accepts vanished zero-supply cleared license", () =>
        {
            EmpireCompleteHumanView MakeTradeView(int frame, decimal money, List<TradedResourceOfferDto> offers, int s2Total, int s3Total)
            {
                var v = BuildView(seat: 1, turn: 50, frame: frame);
                v.Economy.MoneyStock = (float)money;
                v.Economy.MoneyStockExact = money;
                v.Economy.Resources = new()
                {
                    new() { Name = "Strategic02", MapResourceName = "Resource02", IsStrategic = true, IsDiscovered = true, HasAppeared = true, TotalAccessCount = s2Total, TotalAccessCountExact = s2Total },
                    new() { Name = "Strategic03", MapResourceName = "Resource03", IsStrategic = true, IsDiscovered = true, HasAppeared = true, TotalAccessCount = s3Total, TotalAccessCountExact = s3Total }
                };
                v.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
                {
                    OtherEmpireIndex = 2, OtherIsAlive = true, DiplomaticState = "Peace",
                    ExternalTrade = new TradePartnerStateDto
                    {
                        TradeFailureFlags = "None", IsStrategicTradeAllowed = true, StrategicCatalogVisible = true,
                        Offers = offers
                    }
                });
                return v;
            }

            var beforeOffers = new List<TradedResourceOfferDto>
            {
                new() { ResourceName = "Strategic02", ResourceType = "Resource02", IsStrategic = true, PurchasedCount = 5, AvailableCount = 6, AffordableCount = 1, IncreaseTradeFailures = "None", DecreaseTradeFailures = "None", MoneyCostExact = 88m, ValidAccesses = new() { new() { Value = 5 } }, FrozenAccesses = new() },
                new() { ResourceName = "Strategic03", ResourceType = "Resource03", IsStrategic = true, PurchasedCount = 3, AvailableCount = 0, AffordableCount = 0, IncreaseTradeFailures = "None", DecreaseTradeFailures = "None", MoneyCostExact = 100m, ValidAccesses = new() { new() { Value = 3 } }, FrozenAccesses = new() }
            };
            var before = MakeTradeView(500, 700m, beforeOffers, 10, 8);
            var (tErr, cmd) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "buy-all-1", "trade_buy", new() { ["empireId"] = "2", ["op"] = "buy", ["category"] = "Strategic" }, before);
            Assert(tErr == null && cmd != null && cmd.Parameters["buyAllCategory"] == "Strategic", $"Translate failed: {tErr}");

            // After: Strategic02 bought 5->6; Strategic03 (AvailableCount==0, PurchasedCount==3) vanished cleanly from Offers!
            var afterOffers = new List<TradedResourceOfferDto>
            {
                new() { ResourceName = "Strategic02", ResourceType = "Resource02", IsStrategic = true, PurchasedCount = 6, AvailableCount = 6, AffordableCount = 0, IncreaseTradeFailures = "None", DecreaseTradeFailures = "None", MoneyCostExact = 88m, ValidAccesses = new() { new() { Value = 6 } }, FrozenAccesses = new() }
            };
            var after = MakeTradeView(501, 612m, afterOffers, 11, 5);
            var ticket = OkTicket("trade_resource", "OrderBuyAllTradeResourceAccesses", "buy-all-1");
            var res = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd!, ticket, before, after);
            Assert(res.Outcome == OrderOutcomeKind.Applied && res.Feedback.Contains("Bought=3->0", StringComparison.Ordinal) &&
                   res.Feedback.Contains("Bought=5->6", StringComparison.Ordinal),
                $"Cleared zero-supply license in buyAllCategory must verify Applied with Bought=3->0. Got {res.Outcome}: {res.Feedback}");

            // Negative 1: unexpected extra row in latest must stay PendingOrUnverified
            after.Diplomacy.MajorRelations[0].ExternalTrade.Offers.Add(new TradedResourceOfferDto
            {
                ResourceName = "Strategic04", ResourceType = "Resource04", IsStrategic = true, PurchasedCount = 1, AvailableCount = 1
            });
            var extraRowRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd!, ticket, before, after);
            Assert(extraRowRes.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Unexpected extra row in latest must not confirm Applied, got {extraRowRes.Outcome}.");

            // Negative 2: absent item with AvailableCount > 0 must NOT confirm Applied
            before.Diplomacy.MajorRelations[0].ExternalTrade.Offers[1].AvailableCount = 1;
            var afterMissingPositive = MakeTradeView(501, 612m, new() { afterOffers[0] }, 11, 5);
            var (tErr2, cmd2) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "buy-all-2", "trade_buy", new() { ["empireId"] = "2", ["op"] = "buy", ["category"] = "Strategic" }, before);
            Assert(tErr2 == null && cmd2 != null, $"Translate2 failed: {tErr2}");
            var posAbsentRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, cmd2!, OkTicket("trade_resource", "OrderBuyAllTradeResourceAccesses", "buy-all-2"), before, afterMissingPositive);
            Assert(posAbsentRes.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Absent row with AvailableCount>0 must stay PendingOrUnverified, got {posAbsentRes.Outcome}.");
        });

        // R27-4 (B-P2-1 / B-P2-2 / B-P2-3): ActionFailureDiagnostics awake_state, MatchesTrade ResourceType, DemandActionDiffVerifier SupportsBridgeVersion
        run("R27-4 (B-P2-1/2/3): change_army_awake_state echo, MatchesTrade ResourceType/ResourceName, DemandActionDiffVerifier >=0.6.20", () =>
        {
            // B-P2-1: ActionFailureDiagnostics change_army_awake_state
            var v = BuildView(seat: 1, turn: 30, frame: 400);
            v.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 7001UL, OwnerEmpireIndex = 1, Column = 2, Row = 3, TileIndex = 32,
                MovementSpeed = 4f, IsLocked = false,
                OwnCondition = new OwnArmyConditionDto { AwakeState = "Awake", IsLockedByBattle = false },
                Units = new()
                {
                    new() { UnitGuid = 11UL, HealthRatio = 1.0f, MovementRatio = 0.5f, MovementRatioExact = 0.5m },
                    new() { UnitGuid = 12UL, HealthRatio = 0.6f, MovementRatio = 0.75f, MovementRatioExact = 0.75m }
                }
            });
            string diag = SimulationOrderToolHandler.AppendEngineDiagnostics(
                Cmd("change_army_awake_state", new() { ["armyGuid"] = "7001", ["awakeState"] = "SleepUntilHealed" }),
                "Rejected.", v);
            Assert(diag.Contains("AwakeState=Awake", StringComparison.Ordinal) &&
                   diag.Contains("MovementPoints=2/4", StringComparison.Ordinal) &&
                   diag.Contains("DamagedUnits=1/2", StringComparison.Ordinal) &&
                   diag.Contains("Locked=False", StringComparison.Ordinal),
                $"change_army_awake_state diagnostics missing required fields: {diag}");

            // B-P2-2: PreparationOrder.MatchesTrade accepts both ResourceName and ResourceType
            var tv = BuildView(seat: 1, turn: 30, frame: 400);
            tv.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2, OtherIsAlive = true, DiplomaticState = "Peace",
                ExternalTrade = new TradePartnerStateDto
                {
                    Offers = new()
                    {
                        new() { ResourceName = "Luxury12", ResourceType = "Resource12", PurchasedCount = 2, AvailableCount = 5, DecreaseTradeFailures = "None" }
                    }
                }
            });
            var byName = new PreparationOrder { Seat = 1, Tool = "trade_buy", ExpectedPurchased = 2, Args = new() { ["empireId"] = "2", ["op"] = "buy", ["resource"] = "Luxury12", ["count"] = "3" } };
            var byType = new PreparationOrder { Seat = 1, Tool = "trade_buy", ExpectedPurchased = 2, Args = new() { ["empireId"] = "2", ["op"] = "buy", ["resource"] = "Resource12", ["count"] = "3" } };
            Assert(byName.MatchesTrade(tv) && byType.MatchesTrade(tv),
                "MatchesTrade must match both ResourceName and ResourceType.");

            // B-P2-3: DemandActionDiffVerifier uses SupportsBridgeVersion(before, 0, 6, 20) (not hardcoded == ArenaRelease.Current)
            string demandSrc = ReadRepo("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/DemandActionDiffVerifier.cs");
            Assert(demandSrc.Contains("ActionAvailabilityEvaluator.SupportsBridgeVersion(before, 0, 6, 20)", StringComparison.Ordinal) &&
                   !demandSrc.Contains("before.Meta.BridgeVersion==ArenaRelease.Current", StringComparison.Ordinal),
                "DemandActionDiffVerifier must use SupportsBridgeVersion(before, 0, 6, 20).");
            // Behavioral check on future version "0.6.21": bad ticket OrderType must stay PendingOrUnverified
            EmpireCompleteHumanView MakeGrievanceView(int frame, bool linked)
            {
                var gv = BuildView(seat: 1, turn: 40, frame: frame, version: "0.6.21");
                gv.Diplomacy.GrievanceViewerEmpireIndex = 1;
                gv.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto { OtherEmpireIndex = 2, OtherIsAlive = true, DiplomaticState = "Peace" });
                gv.Diplomacy.Grievances.Add(new GrievanceDto
                {
                    Index = 5, AggrievedEmpireIndex = 1, OffenderEmpireIndex = 2, GrievanceType = "BorderTension",
                    TurnCreated = 35, Status = linked ? "Demanded" : "Active", LinkedDemandIndex = linked ? 9 : -1
                });
                if (linked)
                {
                    gv.Diplomacy.Demands.Add(new DemandDto
                    {
                        Index = 9, InitiatorEmpireIndex = 1, TargetEmpireIndex = 2, GrievanceType = "BorderTension",
                        TurnCreated = 35, Status = "Valid", TargetGainType = "Money", MoneyValue = 100f, MoneyValueExact = 100m
                    });
                }
                return gv;
            }
            var gCmd = Cmd("grievance_action", new() { ["otherEmpireIndex"] = "2", ["grievanceIndex"] = "5", ["action"] = "CreateDemand" });
            var badTicket = OkTicket("grievance_action", "WrongNativeOrder");
            var gRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, gCmd, badTicket, MakeGrievanceView(500, false), MakeGrievanceView(501, true));
            Assert(gRes.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Future bridge 0.6.21 must still enforce strict grievance ticket check via SupportsBridgeVersion(0,6,20). Got {gRes.Outcome}.");
        });

        // R27-5 (B-P2-4): PreparationOrder.SocietyAndAdmin.cs bounded AtHandoff validation
        run("R27-5 (B-P2-4): PreparationOrder.SocietyAndAdmin validates all 7 AtHandoff tools and rejects BeforeHandoff / invalid args", () =>
        {
            string opaqueRef = PlayerPingScope.Reference("g", "l", 40, 1, 7, 1, 2, "Defense", "orig");
            PreparationOrder[] validHandoff =
            {
                new() { Seat = 1, Tool = "resolve_event", Args = new() { ["eventId"] = "44", ["choice"] = "0" } },
                new() { Seat = 1, Tool = "resolve_event", Args = new() { ["eventId"] = "osmosis:opaque-key", ["choice"] = "purchase" } },
                new() { Seat = 1, Tool = "repeal_civic", Args = new() { ["civic"] = "Civics_Society01" } },
                new() { Seat = 1, Tool = "city_admin", Args = new() { ["op"] = "policy", ["cityId"] = "101", ["item"] = "Policy_Balanced" } },
                new() { Seat = 1, Tool = "city_admin", Args = new() { ["op"] = "policy", ["cityId"] = "101", ["priorityOrder"] = "Food,Industry,Science,Money" } },
                new() { Seat = 1, Tool = "city_admin", Args = new() { ["op"] = "procession", ["cityId"] = "101" } },
                new() { Seat = 1, Tool = "city_admin", Args = new() { ["op"] = "inquisition", ["cityId"] = "101" } },
                new() { Seat = 1, Tool = "city_admin", Args = new() { ["op"] = "sacrifice", ["cityId"] = "101" } },
                new() { Seat = 1, Tool = "city_admin", Args = new() { ["op"] = "change_capital", ["cityId"] = "101" } },
                new() { Seat = 1, Tool = "army_upkeep", Args = new() { ["op"] = "awake_state", ["armyId"] = "501", ["awakeState"] = "Sleep" } },
                new() { Seat = 1, Tool = "auto_explore", Args = new() { ["armyId"] = "501", ["enabled"] = "true" } },
                new() { Seat = 1, Tool = "map_ping", Args = new() { ["op"] = "create", ["x"] = "1", ["y"] = "2", ["content"] = "Defense", ["targetFilter"] = "AllMajorEmpires" } },
                new() { Seat = 1, Tool = "map_ping", Args = new() { ["op"] = "create", ["x"] = "1", ["y"] = "2", ["content"] = "Offense", ["targetFilter"] = "TileOwner", ["expectedOwner"] = "2" } },
                new() { Seat = 1, Tool = "map_ping", Args = new() { ["op"] = "withdraw", ["reference"] = opaqueRef } },
                new() { Seat = 1, Tool = "rename_entity", Args = new() { ["kind"] = "city", ["entityId"] = "101", ["name"] = "Babylon Prime", ["confirm"] = "true" } }
            };
            foreach (var step in validHandoff)
            {
                Assert(step.IsValid(4, heldTurn: 40), $"Valid AtHandoff step rejected: {step.Tool} {JsonSerializer.Serialize(step.Args)}");
                var beforeStep = new PreparationOrder { Turn = 39, Seat = step.Seat, Tool = step.Tool, Args = new(step.Args) };
                Assert(!beforeStep.IsValid(4, heldTurn: null), $"AtHandoff-only step must be rejected in BeforeHandoff: {step.Tool}");
            }

            PreparationOrder[] invalidHandoff =
            {
                new() { Seat = 1, Tool = "resolve_event", Args = new() { ["eventId"] = "osmosis:k", ["choice"] = "0" } },
                new() { Seat = 1, Tool = "resolve_event", Args = new() { ["eventId"] = "0", ["choice"] = "0" } },
                new() { Seat = 1, Tool = "city_admin", Args = new() { ["op"] = "banish", ["cityId"] = "101" } },
                new() { Seat = 1, Tool = "city_admin", Args = new() { ["op"] = "policy", ["cityId"] = "101", ["item"] = "P", ["priorityOrder"] = "Food,Industry,Science,Money" } },
                new() { Seat = 1, Tool = "city_admin", Args = new() { ["op"] = "policy", ["cityId"] = "101", ["priorityOrder"] = "BadToken" } },
                new() { Seat = 1, Tool = "army_upkeep", Args = new() { ["op"] = "awake_state", ["armyId"] = "501", ["awakeState"] = "InvalidState" } },
                new() { Seat = 1, Tool = "auto_explore", Args = new() { ["armyId"] = "501", ["enabled"] = "yes" } },
                new() { Seat = 1, Tool = "map_ping", Args = new() { ["op"] = "create", ["x"] = "1", ["y"] = "2", ["content"] = "Defense", ["targetFilter"] = "TileOwner", ["expectedOwner"] = "1" } },
                new() { Seat = 1, Tool = "map_ping", Args = new() { ["op"] = "withdraw", ["reference"] = "7" } },
                new() { Seat = 1, Tool = "rename_entity", Args = new() { ["kind"] = "city", ["entityId"] = "101", ["name"] = "Bad%Name", ["confirm"] = "true" } },
                new() { Seat = 1, Tool = "rename_entity", Args = new() { ["kind"] = "city", ["entityId"] = "101", ["name"] = "Good", ["confirm"] = "false" } }
            };
            foreach (var bad in invalidHandoff)
            {
                Assert(!bad.IsValid(4, heldTurn: 40), $"Invalid AtHandoff step accepted: {bad.Tool} {JsonSerializer.Serialize(bad.Args)}");
            }
        });

        // R27-6 (Offline-Bridge UX): LiveUnitPanel & InspectionAndMetaToolHandler offline vs live messaging
        run("R27-6 (Offline-Bridge UX): LiveUnitPanel and army_actions clarify offline snapshot vs live bridge failure", () =>
        {
            var v = BuildView(seat: 1, turn: 40, frame: 500);
            v.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 501UL, OwnerEmpireIndex = 1, Column = 1, Row = 1, TileIndex = 11,
                Units = new() { new() { UnitGuid = 802UL, DefinitionName = "Unit_Scout", HealthRatio = 1f } }
            });
            var offlineUnit = LiveUnitPanel.ReadAsync(v, 1, 40, "unit:802", null, null, CancellationToken.None).GetAwaiter().GetResult();
            Assert(offlineUnit.Succeeded && offlineUnit.Feedback.Contains("XPToNextLevel: Unknown", StringComparison.Ordinal) &&
                   offlineUnit.Feedback.Contains("offline snapshot", StringComparison.OrdinalIgnoreCase),
                $"Offline LiveUnitPanel must clarify offline snapshot: {offlineUnit.Feedback}");

            var liveMissing = LiveUnitPanel.ReadAsync(v, 1, 40, "unit:802", null,
                (_, _, _) => Task.FromResult<DefinitionInspectionDto?>(null), CancellationToken.None).GetAwaiter().GetResult();
            Assert(liveMissing.Succeeded && liveMissing.Feedback.Contains("XPToNextLevel: Unknown", StringComparison.Ordinal) &&
                   liveMissing.Feedback.Contains("from bridge", StringComparison.OrdinalIgnoreCase) &&
                   !liveMissing.Feedback.Contains("offline snapshot", StringComparison.OrdinalIgnoreCase),
                $"Live-bridge fallback in LiveUnitPanel must distinguish bridge unavailability: {liveMissing.Feedback}");

            var ctx = new ToolSessionContext(40, 1, new ArenaMatchConfig(), null!, null!, null!);
            var spec = TurnToolCatalog.AllSpecs["view_panel"];
            var offlineActions = new InspectionAndMetaToolHandler().ExecuteAsync(
                ctx, new LlmToolCall { Id = "vp-1", Name = "view_panel" }, spec,
                new() { ["tab"] = "military", ["targetId"] = "army_actions:501" }, v, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!offlineActions.Succeeded && offlineActions.ErrorCode == "ArmyActionsUnavailable" &&
                   offlineActions.Feedback.Contains("Offline snapshot", StringComparison.OrdinalIgnoreCase),
                $"Offline army_actions must clarify Offline snapshot: {offlineActions.Feedback}");
        });

        // R27-7 (T3-P0-1 / T3-P2-2 / T3-P1-1): WebDashboard CSP/nosniff/500 guard, WatchLive parity, app.js numText XSS hardening
        run("R27-7 (WebDashboard & Observer Parity): Global CSP/nosniff/API 500 guard, WatchLive read-only filter & app.js numText", () =>
        {
            string progSrc = ReadRepo("src/HumankindArena.WebDashboard/Program.cs");
            Assert(progSrc.Contains("X-Content-Type-Options", StringComparison.Ordinal) &&
                   progSrc.Contains("nosniff", StringComparison.Ordinal) &&
                   progSrc.Contains("Content-Security-Policy", StringComparison.Ordinal) &&
                   progSrc.Contains("frame-ancestors 'none'", StringComparison.Ordinal) &&
                   progSrc.Contains("form-action 'none'", StringComparison.Ordinal) &&
                   progSrc.Contains("Status500InternalServerError", StringComparison.Ordinal) &&
                   progSrc.Contains("\"Internal server error.\"", StringComparison.Ordinal),
                "WebDashboard/Program.cs missing global CSP, nosniff, or sanitized /api/* 500 guard.");

            string indexHtml = ReadRepo("src/HumankindArena.WebDashboard/wwwroot/index.html");
            Assert(indexHtml.Contains("http-equiv=\"Content-Security-Policy\"", StringComparison.Ordinal) &&
                   indexHtml.Contains("default-src 'self'", StringComparison.Ordinal) &&
                   indexHtml.Contains("form-action 'none'", StringComparison.Ordinal),
                "WebDashboard/wwwroot/index.html missing matching CSP meta tag.");

            // WatchLive.ReadActivity excludes inspect_definition, battle_preview, army_cursor_preview
            var webAsm = LoadSiblingAssembly("HumankindArena.WebDashboard", "net8.0", "HumankindArena.WebDashboard.dll");
            var libType = webAsm.GetType("HumankindArena.WebDashboard.WatchLibrary")!;
            var cacheType = libType.GetNestedType("ActivityCache", BindingFlags.NonPublic)!;
            var readAct = libType.GetMethod("ReadActivity", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var cacheInst = Activator.CreateInstance(cacheType, nonPublic: true)!;
            string r27Runs = Path.Combine(Path.GetTempPath(), "hk_r27_wl_" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(r27Runs);
            try
            {
                using var libInst = (IDisposable)Activator.CreateInstance(libType, BindingFlags.NonPublic | BindingFlags.Instance, null,
                    new object[] { r27Runs, Array.Empty<string>(), "http://127.0.0.1:18765" }, null)!;
                foreach (string tool in new[] { "inspect_definition", "battle_preview", "army_cursor_preview", "view_panel", "map_ping", "move_army" })
                {
                    byte[] raw = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { Turn = 1, EmpireIndex = 0, Round = 1, ToolName = tool, Succeeded = true }));
                    readAct.Invoke(libInst, new object[] { cacheInst, raw, raw.Length });
                }
            }
            finally { if (Directory.Exists(r27Runs)) Directory.Delete(r27Runs, true); }
            var recentDict = (IDictionary)cacheType.GetField("Recent", BindingFlags.Public | BindingFlags.Instance)!.GetValue(cacheInst)!;
            var keptTools = ((IEnumerable)recentDict[(1, 0)]!).Cast<object>()
                .Select(o => (string)o.GetType().GetProperty("ToolName")!.GetValue(o)!).ToArray();
            Assert(keptTools.Length == 2 && keptTools.Contains("map_ping") && keptTools.Contains("move_army"),
                $"WatchLive.ReadActivity must filter inspect_definition/battle_preview/army_cursor_preview, got: [{string.Join(", ", keptTools)}]");

            // app.js numText / pctNum XSS check via Node
            string appJsPath = Path.Combine(FindRepoRoot(), "src", "HumankindArena.WebDashboard", "wwwroot", "app.js");
            string nodeScript = @"
const fs = require('node:fs');
const src = fs.readFileSync(process.argv[1], 'utf8');
const s = src.indexOf('  function esc(');
const e = src.indexOf('  function signedDec(', s);
const api = new Function(src.slice(s, e) + '\nreturn { esc, numText, pctNum, compactNum };')();
if (api.numText(42) !== '42' || api.numText(null) !== '—' || api.numText('<img src=x onerror=1>').includes('<img'))
  throw new Error('numText failed: ' + api.numText('<img src=x onerror=1>'));
if (api.pctNum('50;background:red') !== 0 || api.pctNum(150) !== 100 || api.pctNum(-5) !== 0 || api.pctNum(42) !== 42)
  throw new Error('pctNum failed');
if (api.compactNum('<b>1</b>').includes('<b>'))
  throw new Error('compactNum XSS');
console.log('R27_APPJS_NUMTEXT_OK');
";
            var psi = new ProcessStartInfo("node", $"-e \"{nodeScript.Replace("\"", "\\\"").Replace("\r", "").Replace("\n", " ")}\" \"{appJsPath}\"")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false
            };
            using var proc = Process.Start(psi)!;
            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(10000);
            Assert(proc.ExitCode == 0 && stdout.Contains("R27_APPJS_NUMTEXT_OK", StringComparison.Ordinal),
                $"app.js numText node verification failed (exit={proc.ExitCode}): {stderr} {stdout}");
        });

        // R27-8 (T3-P1-2): OverlayHud Interlocked generation guard, _detailBoxFont disposal, EmpireIndex check & ReparsePoint safety
        run("R27-8 (OverlayHud): Interlocked _loadGeneration guard, _detailBoxFont disposal, EmpireIndex check & ReparsePoint safety", () =>
        {
            var hudAsm = LoadSiblingAssembly("HumankindArena.OverlayHud", "net8.0-windows", "HumankindArena.OverlayHud.dll");
            var inspType = hudAsm.GetType("HumankindArena.OverlayHud.EmpireInspectorService")!;
            var trackerType = hudAsm.GetType("HumankindArena.OverlayHud.LiveArenaStateTracker")!;

            string formSrc = ReadRepo("src/HumankindArena.OverlayHud/TopLeftOverlayForm.cs");
            string layoutSrc = ReadRepo("src/HumankindArena.OverlayHud/TopLeftOverlayForm.Layout.cs");
            Assert(!formSrc.Contains("_loadingBundle", StringComparison.Ordinal) &&
                   formSrc.Contains("private long _loadGeneration;", StringComparison.Ordinal) &&
                   formSrc.Contains("Interlocked.Increment(ref _loadGeneration)", StringComparison.Ordinal) &&
                   formSrc.Contains("Volatile.Read(ref _loadGeneration)", StringComparison.Ordinal) &&
                   formSrc.Contains("ShouldApplyLoadedBundle", StringComparison.Ordinal) &&
                   formSrc.Contains("private Font? _detailBoxFont;", StringComparison.Ordinal) &&
                   formSrc.Contains("_detailBoxFont?.Dispose();", StringComparison.Ordinal) &&
                   layoutSrc.Contains("_detailBoxFont = nextFont;", StringComparison.Ordinal),
                "TopLeftOverlayForm must replace _loadingBundle with Interlocked _loadGeneration and track/dispose _detailBoxFont.");

            // Behavioral test of ShouldApplyLoadedBundle (runs cleanly under plain net8.0)
            var shouldApply = inspType.GetMethod("ShouldApplyLoadedBundle", BindingFlags.NonPublic | BindingFlags.Static)!;
            Assert((bool)shouldApply.Invoke(null, new object?[] { 5L, 5L, 1, 12, 1, 12 })!, "Matching generation/seat/turn must apply.");
            Assert(!(bool)shouldApply.Invoke(null, new object?[] { 4L, 5L, 1, 12, 1, 12 })!, "Stale generation must be rejected.");
            Assert(!(bool)shouldApply.Invoke(null, new object?[] { 5L, 5L, 2, 12, 1, 12 })!, "Mismatched empireIndex must be rejected.");
            Assert(!(bool)shouldApply.Invoke(null, new object?[] { 5L, 5L, 1, 13, 1, 12 })!, "Mismatched turn must be rejected.");
            Assert(!(bool)shouldApply.Invoke(null, new object?[] { 5L, 5L, null, 12, 1, 12 })!, "Closed inspector (null seat) must be rejected.");

            // EmpireInspectorService EmpireIndex check & IsSafeRegularFile / IsReparsePointPath
            string inspSrc = ReadRepo("src/HumankindArena.OverlayHud/EmpireInspectorService.cs");
            Assert(inspSrc.Contains("live.Meta.EmpireIndex == empireIndex", StringComparison.Ordinal) &&
                   inspSrc.Contains("FileAttributes.ReparsePoint", StringComparison.Ordinal),
                "EmpireInspectorService must verify live.Meta.EmpireIndex == empireIndex and skip ReparsePoint.");
            string tailSrc = ReadRepo("src/HumankindArena.OverlayHud/LiveArenaStateTracker.LogTailers.cs");
            Assert(tailSrc.Contains("FileAttributes.ReparsePoint", StringComparison.Ordinal),
                "LiveArenaStateTracker.LogTailers.cs must skip FileAttributes.ReparsePoint.");

            string tempDir = Path.Combine(Path.GetTempPath(), "hk_r27_hud_" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(tempDir);
            try
            {
                string regularFile = Path.Combine(tempDir, "sample.txt");
                File.WriteAllText(regularFile, "ok");
                var isSafe = inspType.GetMethod("IsSafeRegularFile", BindingFlags.NonPublic | BindingFlags.Static)!;
                var isReparse = trackerType.GetMethod("IsReparsePointPath", BindingFlags.NonPublic | BindingFlags.Static)!;
                Assert((bool)isSafe.Invoke(null, new object?[] { regularFile, tempDir })!, "Regular file must be accepted.");
                Assert(!(bool)isSafe.Invoke(null, new object?[] { Path.Combine(tempDir, "missing.txt"), tempDir })!, "Missing file must be rejected.");
                Assert(!(bool)isReparse.Invoke(null, new object[] { regularFile })!, "Regular file must not be treated as reparse point.");
                // LiveArenaStateTracker safe instantiation on net8.0 without spawning background polling
                var tracker = (IDisposable)Activator.CreateInstance(
                    trackerType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                    new object?[] { "http://127.0.0.1:18765", tempDir, null, false }, null)!;
                tracker.Dispose();
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
            }
        });

        // R27-9 (Platform Tool Contracts & Hygiene): Line caps <= 980, untouched high-water files, zero LocalEmpire/secrets
        run("R27-9 (Hygiene & Caps): All R27 Track 3 C# files <= 980 lines, high-water files untouched, zero LocalEmpire/secrets", () =>
        {
            string root = FindRepoRoot();
            string[] modifiedOrAdded =
            {
                "src/HumankindArena.Orchestrator/Tools/Simulation/SimulationOrderToolHandler.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/StateDiffVerifier.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/MapPingOrders.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/TradeEvidence.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/ActionFailureDiagnostics.cs",
                "src/HumankindArena.Orchestrator/Scenarios/PreparationOrder.cs",
                "src/HumankindArena.Orchestrator/Scenarios/PreparationOrder.SocietyAndAdmin.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/DemandActionDiffVerifier.cs",
                "src/HumankindArena.Orchestrator/Tools/LiveUnitPanel.cs",
                "src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.cs",
                "src/HumankindArena.Orchestrator/Tests/Round27OrchestratorAndPlatform20Tests.cs",
                "src/HumankindArena.WebDashboard/Watch/WatchLive.cs",
                "src/HumankindArena.WebDashboard/Program.cs",
                "src/HumankindArena.OverlayHud/TopLeftOverlayForm.cs",
                "src/HumankindArena.OverlayHud/TopLeftOverlayForm.Layout.cs",
                "src/HumankindArena.OverlayHud/EmpireInspectorService.cs",
                "src/HumankindArena.OverlayHud/LiveArenaStateTracker.LogTailers.cs"
            };
            foreach (string rel in modifiedOrAdded)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing file: {rel}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines <= 980, $"Line cap exceeded for {rel}: {lines} > 980.");
                string raw = File.ReadAllText(full);
                Assert(!Regex.IsMatch(raw, @"sk-[A-Za-z0-9]{10,}"), $"{rel} must not contain synthetic sk- secrets.");
                if (!rel.EndsWith("Tests.cs", StringComparison.Ordinal))
                    Assert(!raw.Contains("LocalEmpire", StringComparison.Ordinal), $"{rel} must not reference LocalEmpire.");
            }
            // Verify untouched high-water files did not grow
            Assert(File.ReadAllLines(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "SocietyAndDiplomacyDiffVerifier.cs")).Length <= 971,
                "SocietyAndDiplomacyDiffVerifier.cs must remain untouched (<= 971 lines).");
        });
    }
}
