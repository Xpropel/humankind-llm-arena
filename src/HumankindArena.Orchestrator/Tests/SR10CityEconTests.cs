using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-10 R12 interrupt-recovery buyout verification (Paid / Received / Unknown separation,
/// zero duplicate submission, fail-closed partial/null snapshot guards):
/// - SR10-CE-1: Timeout/interrupted/failed buyout tickets with populated ObservedBuyout stay PendingOrUnverified.
/// - SR10-CE-2: Pre-flush missing-receipt buyouts emit PendingBuyoutReadback inspect guidance without fake Applied.
/// - SR10-CE-3: Null/partial snapshots, null queue rows, wrong head, duplicate match, bad flags & same frame fail closed.
/// - SR10-CE-4: Valid Money/Influence/Population queued buyouts & shared project buyout apply; identity mismatch rejects.
/// - SR10-CE-5: Hygiene check on BuyoutEvidence.cs and SR10CityEconTests.cs (caps, LF, no BOM, braces, strict purity).
/// </summary>
public static class SR10CityEconTests
{
    private const string GameId = "sr10-r12-game";
    private const string LoadId = "sr10-r12-load";
    private const string BridgeVer = "0.6.20";
    private const int Seat = 1;
    private const int TurnNo = 42;
    private const ulong CityId = 710UL;
    private const ulong QueueKey = 810UL;

    public static void Register(Action<string, Action> run)
    {
        run("SR10-CE-1 (R12): Timeout/interrupted/failed buyout tickets with populated ObservedBuyout stay PendingOrUnverified", () =>
        {
            var before = BuildView(100, new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, ConstructionId = QueueKey, DefinitionName = "District_Test", TargetTileIndex = -1 }
            });
            var after = BuildView(101, new List<QueuedConstructionDto>());
            var cmd = BuildQueuedCmd("Money");

            var isTimeout = BuildQueuedTicket("Money", null);
            isTimeout.IsTimeout = true;
            var r1 = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, isTimeout, before, after);
            Assert(r1.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"IsTimeout=true with populated ObservedBuyout must stay PendingOrUnverified, got {r1.Outcome}");

            var timeoutResp = BuildQueuedTicket("Money", null);
            timeoutResp.OrderResponse = "Timeout";
            var r2 = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, timeoutResp, before, after);
            Assert(r2.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"OrderResponse=Timeout must stay PendingOrUnverified, got {r2.Outcome}");

            var badPost = BuildQueuedTicket("Money", null);
            badPost.PostOrderResponse = "Pending";
            var r3 = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, badPost, before, after);
            Assert(r3.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"PostOrderResponse!=Valid must stay PendingOrUnverified, got {r3.Outcome}");

            var failed = BuildQueuedTicket("Money", null);
            failed.Succeeded = false;
            var r4 = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, failed, before, after);
            Assert(r4.Outcome == OrderOutcomeKind.Failed,
                $"Succeeded=false with ObservedBuyout must never be rescued to Applied (expected Failed), got {r4.Outcome}");
            var buyoutEvidence = typeof(SimulationOrderToolHandler).GetMethod(
                "BuyoutEvidence", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(buyoutEvidence != null, "BuyoutEvidence method must exist on SimulationOrderToolHandler.");
            var r4Direct = ((OrderOutcomeKind Outcome, string Feedback))buyoutEvidence!.Invoke(
                null, new object[] { cmd, failed, before, after })!;
            Assert(r4Direct.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"BuyoutEvidence direct guard on Succeeded=false must return PendingOrUnverified, got {r4Direct.Outcome}");

            var projectCmd = BuildQueuedCmd("Population");
            var projectTimeout = BuildProjectTicket();
            projectTimeout.IsTimeout = true;
            var projBefore = BuildProjectView(100, includeInQueue: true, includeMember: true, status: "InConstruction");
            var projAfter = BuildProjectView(101, includeInQueue: false, includeMember: true, status: "Finished");
            var r5 = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, projectCmd, projectTimeout, projBefore, projAfter);
            Assert(r5.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Timed-out project buyout must stay PendingOrUnverified, got {r5.Outcome}");
        });

        run("SR10-CE-2 (R12): Pre-flush missing-receipt buyouts emit non-proof inspect readback and never duplicate-order advice", () =>
        {
            var before = BuildView(120, new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, ConstructionId = QueueKey, DefinitionName = "District_Test", TargetTileIndex = -1 }
            });
            before.Settlements[0].Population = 12f;
            var afterEmpty = BuildView(121, new List<QueuedConstructionDto>());
            afterEmpty.Settlements[0].Population = 10f;
            var afterSame = BuildView(121, new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, ConstructionId = QueueKey, DefinitionName = "District_Test", TargetTileIndex = -1 }
            });
            var afterDifferent = BuildView(121, new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, ConstructionId = 999UL, DefinitionName = "District_Next", TargetTileIndex = -1 }
            });

            var cmdPop = BuildQueuedCmd("Population");
            var noReceipt = new GameActionResultDto
            {
                ActionId = cmdPop.ActionId, ActionType = cmdPop.ActionType,
                OrderType = "OrderBuyoutConstructionWithPopulationAt",
                Succeeded = true, OrderResponse = "Valid", PostOrderResponse = "Valid",
                ObservedBuyout = null
            };

            var rEmpty = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmdPop, noReceipt, before, afterEmpty);
            Assert(rEmpty.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rEmpty.Feedback.Contains("queue empty", StringComparison.Ordinal) &&
                   rEmpty.Feedback.Contains("do not prove payment or completion", StringComparison.Ordinal) &&
                   rEmpty.Feedback.Contains($"Before any new order check view_panel(tab=\"cities\",targetId=\"{CityId}:queue\").", StringComparison.Ordinal),
                $"Empty queue readback mismatch: {rEmpty.Outcome} / {rEmpty.Feedback}");

            var rSame = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmdPop, noReceipt, before, afterSame);
            Assert(rSame.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rSame.Feedback.Contains("same [0] District_Test", StringComparison.Ordinal) &&
                   rSame.Feedback.Contains("do not prove payment or completion", StringComparison.Ordinal),
                $"Same head readback mismatch: {rSame.Outcome} / {rSame.Feedback}");

            var rDiff = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmdPop, noReceipt, before, afterDifferent);
            Assert(rDiff.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rDiff.Feedback.Contains("different [0] District_Next", StringComparison.Ordinal) &&
                   rDiff.Feedback.Contains("do not prove payment or completion", StringComparison.Ordinal),
                $"Different head readback mismatch: {rDiff.Outcome} / {rDiff.Feedback}");

            var timedOutNoReceipt = new GameActionResultDto
            {
                ActionId = cmdPop.ActionId, ActionType = cmdPop.ActionType,
                OrderType = "OrderBuyoutConstructionWithPopulationAt",
                Succeeded = false, IsTimeout = true, OrderResponse = "Timeout",
                ObservedBuyout = null
            };
            var rTimeout = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmdPop, timedOutNoReceipt, before, afterEmpty);
            Assert(rTimeout.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rTimeout.Feedback.Contains("PENDING [Timeout]:", StringComparison.Ordinal) &&
                   rTimeout.Feedback.Contains("do NOT blindly re-issue the same order (duplicate submission).", StringComparison.Ordinal),
                $"Timed-out missing-receipt buyout must emit non-duplicate timeout warning: {rTimeout.Feedback}");

            var pendingNoReceipt = new GameActionResultDto
            {
                ActionId = cmdPop.ActionId, ActionType = cmdPop.ActionType,
                OrderType = "OrderBuyoutConstructionWithPopulationAt",
                Succeeded = true, OrderResponse = "Pending", PostOrderResponse = "Pending",
                ObservedBuyout = null
            };
            var rPending = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmdPop, pendingNoReceipt, before, afterEmpty);
            Assert(rPending.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   rPending.Feedback.Contains("Inspect the settlement before any further purchase.", StringComparison.Ordinal),
                $"Unbound missing-receipt buyout must fall back to inspect warning: {rPending.Feedback}");
        });

        run("SR10-CE-3 (R12): Null/partial snapshots, wrong head, duplicate match, incomplete flags & same frame fail closed", () =>
        {
            var validBefore = BuildView(200, new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, ConstructionId = QueueKey, DefinitionName = "District_Test", TargetTileIndex = -1 }
            });
            var validAfter = BuildView(201, new List<QueuedConstructionDto>());
            var cmd = BuildQueuedCmd("Money");
            var ticket = BuildQueuedTicket("Money", null);

            var nullUnavailAfter = BuildView(201, new List<QueuedConstructionDto>());
            nullUnavailAfter.UnavailableSections = null!;
            AssertPending(cmd, ticket, validBefore, nullUnavailAfter, "null after.UnavailableSections");

            var nullUnavailBefore = BuildView(200, new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, ConstructionId = QueueKey, DefinitionName = "District_Test", TargetTileIndex = -1 }
            });
            nullUnavailBefore.UnavailableSections = null!;
            AssertPending(cmd, ticket, nullUnavailBefore, validAfter, "null before.UnavailableSections");

            var nullSettlements = BuildView(201, new List<QueuedConstructionDto>());
            nullSettlements.Settlements = null!;
            AssertPending(cmd, ticket, validBefore, nullSettlements, "null after.Settlements");

            var nullAfterQueue = BuildView(201, new List<QueuedConstructionDto>());
            nullAfterQueue.Settlements[0].ConstructionQueue = null!;
            AssertPending(cmd, ticket, validBefore, nullAfterQueue, "null after.ConstructionQueue");

            var nullQueueRowBefore = BuildView(200, new List<QueuedConstructionDto>
            {
                null!,
                new() { QueueIndex = 0, ConstructionId = QueueKey, DefinitionName = "District_Test", TargetTileIndex = -1 }
            });
            AssertPending(cmd, ticket, nullQueueRowBefore, validAfter, "null row in before.ConstructionQueue");

            var dupMatchBefore = BuildView(200, new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, ConstructionId = 999UL, DefinitionName = "Other", TargetTileIndex = -1 },
                new() { QueueIndex = 1, ConstructionId = QueueKey, DefinitionName = "District_Test", TargetTileIndex = -1 }
            });
            AssertPending(cmd, ticket, dupMatchBefore, validAfter, "split QueueIndex=0 and ConstructionId match");

            var wrongDefBefore = BuildView(200, new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, ConstructionId = QueueKey, DefinitionName = "District_Other", TargetTileIndex = -1 }
            });
            AssertPending(cmd, ticket, wrongDefBefore, validAfter, "wrong head DefinitionName");

            var availCmd = new GameActionCommandDto
            {
                ActionId = "buy-avail-r12", ActionType = "buyout_available_construction",
                Parameters = new Dictionary<string, string>
                {
                    ["settlementGuid"] = CityId.ToString(), ["constructibleName"] = "District_Direct",
                    ["currency"] = "Money"
                }
            };
            var availTicket = BuildDirectTicket("buy-avail-r12", "District_Direct", null);
            var availBeforeNullList = BuildView(200, new List<QueuedConstructionDto>());
            availBeforeNullList.Settlements[0].AvailableConstructions = null!;
            AssertPending(availCmd, availTicket, availBeforeNullList, validAfter, "null before.AvailableConstructions");

            var availBeforeNullQueue = BuildView(200, new List<QueuedConstructionDto>());
            availBeforeNullQueue.Settlements[0].ConstructionQueue = null!;
            AssertPending(availCmd, availTicket, availBeforeNullQueue, validAfter, "null before.ConstructionQueue on direct buyout");

            var notBoughtOut = BuildQueuedTicket("Money", null);
            notBoughtOut.ObservedBuyout!.HasBeenBoughtOut = false;
            AssertPending(cmd, notBoughtOut, validBefore, validAfter, "HasBeenBoughtOut=false");

            var notCompleted = BuildQueuedTicket("Money", null);
            notCompleted.ObservedBuyout!.Completed = false;
            AssertPending(cmd, notCompleted, validBefore, validAfter, "Completed=false");

            var badFlags = BuildQueuedTicket("Money", null);
            badFlags.ObservedBuyout!.FailureFlags = "NotEnoughMoney";
            AssertPending(cmd, badFlags, validBefore, validAfter, "FailureFlags!=None");

            var sameFrameAfter = BuildView(200, new List<QueuedConstructionDto>());
            AssertPending(cmd, ticket, validBefore, sameFrameAfter, "non-advancing SandboxFrame");
        });

        run("SR10-CE-4 (R12): Valid Money/Influence/Population & shared project buyouts apply; identity mismatches reject", () =>
        {
            var before = BuildView(300, new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, ConstructionId = QueueKey, DefinitionName = "District_Test", TargetTileIndex = -1 }
            });
            var after = BuildView(301, new List<QueuedConstructionDto>());

            var moneyRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                Seat, BuildQueuedCmd("Money"), BuildQueuedTicket("Money", null), before, after);
            Assert(moneyRes.Outcome == OrderOutcomeKind.Applied &&
                   moneyRes.Feedback.Contains("Native payment 50 Money.", StringComparison.Ordinal),
                $"Money queued buyout mismatch: {moneyRes.Outcome} / {moneyRes.Feedback}");

            var infRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                Seat, BuildQueuedCmd("Influence"), BuildQueuedTicket("Influence", null), before, after);
            Assert(infRes.Outcome == OrderOutcomeKind.Applied &&
                   infRes.Feedback.Contains("Native payment 25 Influence.", StringComparison.Ordinal),
                $"Influence queued buyout mismatch: {infRes.Outcome} / {infRes.Feedback}");

            var popRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                Seat, BuildQueuedCmd("Population"), BuildQueuedTicket("Population", null), before, after);
            Assert(popRes.Outcome == OrderOutcomeKind.Applied &&
                   popRes.Feedback.Contains("Native payment 2 Population.", StringComparison.Ordinal),
                $"Population queued buyout mismatch: {popRes.Outcome} / {popRes.Feedback}");

            var projBefore = BuildProjectView(300, includeInQueue: true, includeMember: true, status: "InConstruction");
            var projAfter = BuildProjectView(301, includeInQueue: false, includeMember: true, status: "Finished");
            var projRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                Seat, BuildQueuedCmd("Population"), BuildProjectTicket(), projBefore, projAfter);
            Assert(projRes.Outcome == OrderOutcomeKind.Applied &&
                   projRes.Feedback.Contains("Native project completion confirmed for Wonder_Parent via Wonder_Part", StringComparison.Ordinal) &&
                   projRes.Feedback.Contains("Native payment 3 Population.", StringComparison.Ordinal),
                $"Project queued buyout mismatch: {projRes.Outcome} / {projRes.Feedback}");

            var wrongAction = BuildQueuedTicket("Money", null);
            wrongAction.ObservedBuyout!.ActionId = "other-action";
            AssertPending(BuildQueuedCmd("Money"), wrongAction, before, after, "mismatched ActionId");

            var wrongLoad = BuildQueuedTicket("Money", null);
            wrongLoad.ObservedBuyout!.LoadId = "other-load";
            AssertPending(BuildQueuedCmd("Money"), wrongLoad, before, after, "mismatched LoadId");

            var wrongGame = BuildQueuedTicket("Money", null);
            wrongGame.ObservedBuyout!.GameId = "other-game";
            AssertPending(BuildQueuedCmd("Money"), wrongGame, before, after, "mismatched GameId");

            var wrongTurn = BuildQueuedTicket("Money", null);
            wrongTurn.ObservedBuyout!.Turn = TurnNo + 1;
            AssertPending(BuildQueuedCmd("Money"), wrongTurn, before, after, "mismatched Turn");

            var wrongSeat = BuildQueuedTicket("Money", null);
            wrongSeat.ObservedBuyout!.ViewerEmpireIndex = Seat + 1;
            AssertPending(BuildQueuedCmd("Money"), wrongSeat, before, after, "mismatched ViewerEmpireIndex");
        });

        run("SR10-CE-5: Hygiene check on BuyoutEvidence.cs and SR10CityEconTests.cs", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap, int MaxGvod)[] files =
            {
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BuyoutEvidence.cs", 1000, 5),
                ("src/HumankindArena.Orchestrator/Tests/SR10CityEconTests.cs", 1000, 0)
            };
            foreach (var (rel, cap, maxGvod) in files)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), rel + " must not contain UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                int lines = CountLines(text);
                Assert(lines <= cap, $"{rel} exceeded cap ({lines} > {cap}).");
                Assert(!text.Contains('\r'), rel + " must use pure LF.");
                string code = StripCommentsAndStrings(text);
                Assert(CountBraces(code) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"catch\s*(\([^)]*\))?\s*\{\s*\}", RegexOptions.Singleline), rel + " has empty catch.");
                Assert(!code.Contains("?? int.MaxValue", StringComparison.Ordinal), rel + " uses ?? int.MaxValue.");
                Assert(Regex.Matches(code, @"\.GetValueOrDefault\(").Count <= maxGvod, $"{rel} exceeded maxGvod={maxGvod}.");
                if (!rel.EndsWith("SR10CityEconTests.cs", StringComparison.Ordinal))
                    Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), rel + " contains ?? 0.");
            }
        });
    }

    private static void AssertPending(GameActionCommandDto cmd, GameActionResultDto ticket,
        EmpireCompleteHumanView before, EmpireCompleteHumanView after, string label)
    {
        var result = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(Seat, cmd, ticket, before, after);
        Assert(result.Outcome == OrderOutcomeKind.PendingOrUnverified,
            $"{label} must return PendingOrUnverified, got {result.Outcome}: {result.Feedback}");
    }

    private static EmpireCompleteHumanView BuildView(int frame, List<QueuedConstructionDto> queue) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            GameId = GameId, LoadId = LoadId, BridgeVersion = BridgeVer,
            EmpireIndex = Seat, Turn = TurnNo, SandboxFrame = frame
        },
        UnavailableSections = new List<string>(),
        Settlements = new List<SettlementCompleteState>
        {
            new()
            {
                SettlementGuid = CityId, Status = "City",
                ConstructionQueue = queue,
                ObservedConstructionQueueLength = queue.Count,
                AvailableConstructions = new List<AvailableConstructionDto>(),
                Districts = new List<DistrictCompleteState>()
            }
        },
        WondersAndProjects = new WondersAndProjectsState
        {
            EmpireWideConstructions = new List<EmpireWideConstructionDto>()
        }
    };

    private static EmpireCompleteHumanView BuildProjectView(int frame, bool includeInQueue, bool includeMember, string status)
    {
        var queue = includeInQueue
            ? new List<QueuedConstructionDto>
            {
                new()
                {
                    QueueIndex = 0, ConstructionId = QueueKey, DefinitionName = "Wonder_Part",
                    Category = "EmpireWideConstructionParticipation", TargetTileIndex = -1
                }
            }
            : new List<QueuedConstructionDto>();
        var view = BuildView(frame, queue);
        view.WondersAndProjects.EmpireWideConstructions = new List<EmpireWideConstructionDto>
        {
            new()
            {
                IsAllocated = true, EmpireIndex = Seat, VisibleSiteOnly = false,
                DefinitionName = "Wonder_Parent", ParticipationDefinitionName = "Wonder_Part",
                ParticipantsObserved = true, Status = status, TileIndex = 444,
                ParticipatingSettlementGuids = includeMember ? new List<ulong> { CityId } : new List<ulong>()
            }
        };
        return view;
    }

    private static GameActionCommandDto BuildQueuedCmd(string currency) => new()
    {
        ActionId = "buy-r12", ActionType = "buyout_construction",
        Parameters = new Dictionary<string, string>
        {
            ["settlementGuid"] = CityId.ToString(),
            ["constructionId"] = QueueKey.ToString(),
            ["constructionIndex"] = "0",
            ["currency"] = currency
        }
    };

    private static GameActionResultDto BuildQueuedTicket(string currency, int? tile)
    {
        bool pop = currency == "Population";
        string native = pop ? "OrderBuyoutConstructionWithPopulationAt" : "OrderBuyoutConstructionAt";
        return new GameActionResultDto
        {
            ActionId = "buy-r12", ActionType = "buyout_construction",
            OrderType = native, Succeeded = true,
            OrderResponse = "Valid", PostOrderResponse = "Valid",
            ObservedBuyout = new OwnBuyoutCompletionDto
            {
                ActionId = "buy-r12", GameId = GameId, LoadId = LoadId,
                ViewerEmpireIndex = Seat, Turn = TurnNo, SettlementGuid = CityId,
                ConstructionId = QueueKey, DefinitionName = "District_Test",
                TileIndex = tile, OrderType = native,
                HasBeenBuyWith = currency, OrderCurrencyType = pop ? null : currency,
                MoneyPaidExact = currency == "Money" ? 50m : null,
                InfluencePaidExact = currency == "Influence" ? 25m : null,
                PopulationInvested = pop ? 2 : null,
                HasBeenBoughtOut = true, Completed = true, FailureFlags = "None"
            }
        };
    }

    private static GameActionResultDto BuildDirectTicket(string actionId, string defName, int? tile) => new()
    {
        ActionId = actionId, ActionType = "buyout_available_construction",
        OrderType = "OrderBuyoutAvailableConstruction", Succeeded = true,
        OrderResponse = "Valid", PostOrderResponse = "Valid",
        ObservedBuyout = new OwnBuyoutCompletionDto
        {
            ActionId = actionId, GameId = GameId, LoadId = LoadId,
            ViewerEmpireIndex = Seat, Turn = TurnNo, SettlementGuid = CityId,
            ConstructionId = 900UL, DefinitionName = defName,
            TileIndex = tile, OrderType = "OrderBuyoutAvailableConstruction",
            HasBeenBuyWith = "Money", OrderCurrencyType = "Money",
            MoneyPaidExact = 75m, InfluencePaidExact = 0m,
            HasBeenBoughtOut = true, Completed = true, FailureFlags = "None"
        }
    };

    private static GameActionResultDto BuildProjectTicket() => new()
    {
        ActionId = "buy-r12", ActionType = "buyout_construction",
        OrderType = "OrderBuyoutConstructionWithPopulationAt", Succeeded = true,
        OrderResponse = "Valid", PostOrderResponse = "Valid",
        ObservedBuyout = new OwnBuyoutCompletionDto
        {
            ActionId = "buy-r12", GameId = GameId, LoadId = LoadId,
            ViewerEmpireIndex = Seat, Turn = TurnNo, SettlementGuid = CityId,
            ConstructionId = QueueKey, DefinitionName = "Wonder_Part",
            TileIndex = null, OrderType = "OrderBuyoutConstructionWithPopulationAt",
            HasBeenBuyWith = null, OrderCurrencyType = null,
            PopulationInvested = 3,
            HasBeenBoughtOut = null, Completed = null, FailureFlags = null,
            Project = new OwnProjectBuyoutDto
            {
                DefinitionName = "Wonder_Parent", Status = "Finished",
                BuyOutType = "Population", FailureFlags = "None",
                PopulationBoughtOutPaidExact = 3m
            }
        }
    };

    private static int CountLines(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int count = text.Count(ch => ch == '\n');
        return text.EndsWith('\n') ? count : count + 1;
    }

    private static int CountBraces(string code)
    {
        int depth = 0;
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            else if (code[i] == '}') depth--;
        }
        return depth;
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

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

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR10-CityEcon assertion failed: " + message);
    }
}
