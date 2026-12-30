using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-18 Diplomacy deep verification suite (ReceiptProbes R04, R14 multi-party surrender, Gift 17-field BilateralEvidence):
    /// - SR18-SocDiplo-1 (R04): Runs all 8 ReceiptProbes Grievance Renounce cases plus ConcurrentDemandEscalation, ConcurrentLink, and IncompleteBefore — ONLY Correct returns Applied.
    /// - SR18-SocDiplo-2 (R14): Verifies SurrenderBinding.OfferKey isolates simultaneous multi-party surrender drafts and SurrenderOrders.cs enforces unique offer + Winner/Loser/EmpireToFill match.
    /// - SR18-SocDiplo-3 (Gift 17 fields): Exercises real configure_gift(open) and configure_gift(propose) through BilateralEvidence with all 7 OwnGiftDraftDto and 10 GiftPropositionDto fields, rejecting mismatched MoneyExact or lingering GiftDraft.
    /// - SR18-SocDiplo-4: Line-cap, pure-LF, no-BOM, secret-free, and strict purity across SR-18 owned files.
    /// </summary>
    public static class SR18SocDiploTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        private static readonly MethodInfo VerifyMethod = typeof(SimulationOrderToolHandler).GetMethod(
            "VerifySimulationStateDiffOutcome",
            BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("VerifySimulationStateDiffOutcome not found.");

        public static void Register(Action<string, Action> run)
        {
            run("SR18-SocDiplo-1: R04 grievance renounce rejects disappearance, same-frame, target-change, incomplete-before, and concurrent escalation", () =>
            {
                string[] modes =
                {
                    "Unchanged", "PresentSameFrame", "Correct", "GoneSameFrame", "GoneIncomplete",
                    "GoneComplete", "GoneOtherRelation", "ChangedTarget",
                    "ConcurrentDemandEscalation", "ConcurrentLink", "IncompleteBefore"
                };

                foreach (string mode in modes)
                {
                    var before = BuildGrievanceView(frame: 101);
                    var after = BuildGrievanceView(frame: mode.Contains("SameFrame", StringComparison.Ordinal) ? 101 : 102);
                    if (mode.StartsWith("Gone", StringComparison.Ordinal)) after.Diplomacy.Grievances.Clear();
                    if (mode == "GoneOtherRelation") after.Diplomacy.MajorRelations[0].DiplomaticState = "War";
                    if (mode == "GoneIncomplete") after.UnavailableSections.Add("Diplomacy");
                    if (mode == "IncompleteBefore") before.UnavailableSections.Add("Diplomacy");
                    if (mode is "Correct" or "ChangedTarget" or "PresentSameFrame" or "IncompleteBefore")
                    {
                        after.Diplomacy.Grievances[0].Status = "Renounced";
                        after.Diplomacy.Grievances[0].Renounced = true;
                    }
                    if (mode == "ChangedTarget") after.Diplomacy.Grievances[0].TargetTerritoryIndex = 29;
                    if (mode == "ConcurrentDemandEscalation")
                    {
                        after.Diplomacy.Grievances[0].Status = "Superseded";
                        after.Diplomacy.Grievances[0].OverridedByDemand = true;
                        after.Diplomacy.Grievances[0].LinkedDemandIndex = 4;
                    }
                    if (mode == "ConcurrentLink")
                    {
                        after.Diplomacy.Grievances[0].Status = "Active";
                        after.Diplomacy.Grievances[0].LinkedDemandIndex = 4;
                    }

                    var cmd = new GameActionCommandDto
                    {
                        ActionId = "grievance-sr18",
                        ActionType = "grievance_action",
                        Parameters = new Dictionary<string, string>
                        {
                            ["otherEmpireIndex"] = "2",
                            ["action"] = "RenounceGrievance",
                            ["grievanceIndex"] = "8"
                        }
                    };
                    var ticket = new GameActionResultDto
                    {
                        ActionId = cmd.ActionId,
                        ActionType = cmd.ActionType,
                        Succeeded = true,
                        OrderType = "OrderExecuteGrievanceAction",
                        OrderResponse = "Valid",
                        PostOrderResponse = "Valid",
                        PostOrderResponseValue = 1
                    };

                    var (outcome, text) = InvokeVerify(1, cmd, ticket, before, after);
                    if (mode == "Correct")
                    {
                        Assert(outcome == OrderOutcomeKind.Applied,
                            "Expected Applied for Correct renounce, got " + outcome + ": " + text);
                    }
                    else
                    {
                        Assert(outcome == OrderOutcomeKind.PendingOrUnverified,
                            "Expected PendingOrUnverified for " + mode + ", got " + outcome + ": " + text);
                    }
                }
            });

            run("SR18-SocDiplo-2: R14 isolates simultaneous multi-party surrender drafts per partner and pool slot", () =>
            {
                string keyE1 = SurrenderBinding.OfferKey("scope-sr18", viewer: 0, turn: 296, winner: 0, loser: 1, slot: 3);
                string keyE2 = SurrenderBinding.OfferKey("scope-sr18", viewer: 0, turn: 296, winner: 0, loser: 2, slot: 4);
                string keyE1SlotDup = SurrenderBinding.OfferKey("scope-sr18", viewer: 0, turn: 296, winner: 0, loser: 1, slot: 4);
                string keyE1NextTurn = SurrenderBinding.OfferKey("scope-sr18", viewer: 0, turn: 297, winner: 0, loser: 1, slot: 3);

                Assert(keyE1 != null && keyE1.Length == 64 &&
                       keyE2 != null && keyE2.Length == 64 &&
                       keyE1 != keyE2 && keyE1 != keyE1SlotDup && keyE1 != keyE1NextTurn,
                    "SurrenderBinding.OfferKey must uniquely bind (scope, viewer, turn, winner, loser, slot).");

                string root = FindRepoRoot();
                string orders = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "SurrenderOrders.cs"), Utf8NoBom);
                Assert(orders.Contains("if (selected.Length!=1)return false;", StringComparison.Ordinal) &&
                       orders.Contains("raw.WinnerEmpire!=existing.WinnerEmpireIndex || raw.LoserEmpire!=existing.LoserEmpireIndex", StringComparison.Ordinal) &&
                       orders.Contains("raw.EmpireToFill!=existing.EmpireToFill", StringComparison.Ordinal) &&
                       orders.Contains("[ClientEstimate; native EngineFailureFlags authoritative]", StringComparison.Ordinal),
                    "SurrenderOrders.cs lost multi-party OfferKey uniqueness or R14 ClientEstimate labeling.");
            });

            run("SR18-SocDiplo-3: configure_gift open and propose verify all 7 OwnGiftDraftDto and 10 GiftPropositionDto fields end-to-end", () =>
            {
                string draftReview = new string('A', 64);
                string postedReview = new string('B', 64);

                // 1. configure_gift(op="open")
                var openBefore = BuildGiftView(frame: 500, withStartButton: true);
                var openAfter = BuildGiftView(frame: 501, withStartButton: false);
                openAfter.Diplomacy.MajorRelations[0].GiftDraft = new OwnGiftDraftDto
                {
                    Sender = 0,
                    Recipient = 1,
                    Money = 0m,
                    Influence = 0m,
                    CancelOnly = false,
                    Entities = new List<ulong>(),
                    Review = draftReview
                };
                var openCmd = new GameActionCommandDto
                {
                    ActionId = "gift-open",
                    ActionType = "configure_gift",
                    Parameters = new Dictionary<string, string> { ["op"] = "open", ["otherEmpireIndex"] = "1" }
                };
                var openTicket = new GameActionResultDto
                {
                    ActionId = openCmd.ActionId,
                    ActionType = openCmd.ActionType,
                    Succeeded = true,
                    OrderType = "OrderDiplomaticAction",
                    OrderResponse = "Valid",
                    PostOrderResponse = "Valid",
                    PostOrderResponseValue = 1
                };
                var (openOutcome, openMsg) = InvokeVerify(0, openCmd, openTicket, openBefore, openAfter);
                Assert(openOutcome == OrderOutcomeKind.Applied && openMsg.Contains("opened for E1", StringComparison.Ordinal),
                    "Expected Applied for configure_gift(open), got " + openOutcome + ": " + openMsg);

                // 2. configure_gift(op="propose") with full 7-field draft -> full 10-field posted gift
                var propBefore = BuildGiftView(frame: 502, withStartButton: false);
                propBefore.Diplomacy.MajorRelations[0].GiftDraft = new OwnGiftDraftDto
                {
                    Sender = 0,
                    Recipient = 1,
                    Money = 125m,
                    Influence = 40m,
                    CancelOnly = false,
                    Entities = new List<ulong>(),
                    Review = draftReview
                };
                var propAfter = BuildGiftView(frame: 503, withStartButton: false);
                propAfter.Diplomacy.PendingGifts.Add(new GiftPropositionDto
                {
                    Review = postedReview,
                    InitiatorEmpireIndex = 0,
                    OtherEmpireIndex = 1,
                    IsInitiator = true,
                    Status = "Proposed",
                    ProposedAtTurn = 296,
                    MoneyCurrent = 125f,
                    MoneyExact = 125m,
                    InfluenceCurrent = 40f,
                    InfluenceExact = 40m,
                    AvailableEntities = new List<GiftEntityOptionDto>()
                });
                var propCmd = new GameActionCommandDto
                {
                    ActionId = "gift-propose",
                    ActionType = "configure_gift",
                    Parameters = new Dictionary<string, string>
                    {
                        ["op"] = "propose",
                        ["otherEmpireIndex"] = "1",
                        ["review"] = draftReview
                    }
                };
                var propTicket = new GameActionResultDto
                {
                    ActionId = propCmd.ActionId,
                    ActionType = propCmd.ActionType,
                    Succeeded = true,
                    OrderType = "OrderDiplomaticAction",
                    OrderResponse = "Valid",
                    PostOrderResponse = "Valid",
                    PostOrderResponseValue = 1
                };
                var (propOutcome, propMsg) = InvokeVerify(0, propCmd, propTicket, propBefore, propAfter);
                Assert(propOutcome == OrderOutcomeKind.Applied && propMsg.Contains("Money 125, Influence 40", StringComparison.Ordinal),
                    "Expected Applied for configure_gift(propose), got " + propOutcome + ": " + propMsg);

                // Negative A: mismatched MoneyExact stays PendingOrUnverified
                propAfter.Diplomacy.PendingGifts[0].MoneyCurrent = 120f;
                propAfter.Diplomacy.PendingGifts[0].MoneyExact = 120m;
                var (badMoney, _) = InvokeVerify(0, propCmd, propTicket, propBefore, propAfter);
                Assert(badMoney == OrderOutcomeKind.PendingOrUnverified,
                    "Mismatched posted MoneyExact must stay PendingOrUnverified, got " + badMoney);

                // Negative B: lingering GiftDraft stays PendingOrUnverified
                propAfter.Diplomacy.PendingGifts[0].MoneyCurrent = 125f;
                propAfter.Diplomacy.PendingGifts[0].MoneyExact = 125m;
                propAfter.Diplomacy.MajorRelations[0].GiftDraft = new OwnGiftDraftDto
                {
                    Sender = 0, Recipient = 1, Money = 125m, Influence = 40m,
                    CancelOnly = false, Entities = new List<ulong>(), Review = draftReview
                };
                var (lingering, _) = InvokeVerify(0, propCmd, propTicket, propBefore, propAfter);
                Assert(lingering == OrderOutcomeKind.PendingOrUnverified,
                    "Lingering GiftDraft after propose must stay PendingOrUnverified, got " + lingering);
            });

            run("SR18-SocDiplo-4: SR-18 owned files satisfy line-cap, pure-LF, no-BOM, secret-free, and strict purity", () =>
            {
                string root = FindRepoRoot();
                string[] files =
                {
                    Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diffs", "DemandActionDiffVerifier.cs"),
                    Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR18SocDiploTests.cs")
                };
                string[] forbidden = { "?? " + "0", "?? " + "int.MaxValue", ".GetValueOrDefault" + "()", "sk-" + "st-" };
                var silentCatch = new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.Compiled);

                foreach (string path in files)
                {
                    Assert(File.Exists(path), "Missing owned file: " + path);
                    byte[] raw = File.ReadAllBytes(path);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), path + " must not have UTF-8 BOM.");
                    Assert(Array.IndexOf(raw, (byte)0x0D) < 0, path + " must use pure LF.");
                    string text = Utf8NoBom.GetString(raw);
                    int lines = text.Length == 0 ? 0 : text.Count(c => c == '\n') + (text.EndsWith("\n", StringComparison.Ordinal) ? 0 : 1);
                    Assert(lines <= 1000, path + " exceeds 1,000 lines (" + lines + ").");
                    foreach (string tok in forbidden)
                    {
                        Assert(!text.Contains(tok, StringComparison.Ordinal), path + " contains forbidden token.");
                    }
                    Assert(!silentCatch.IsMatch(text), path + " contains silent empty catch block.");
                }

                string selfText = File.ReadAllText(files[1], Utf8NoBom);
                Assert(!selfText.Contains("= " + "-1", StringComparison.Ordinal), "SR18SocDiploTests.cs must stay free of negative-one literals.");
            });
        }

        private static (OrderOutcomeKind Outcome, string Text) InvokeVerify(
            int viewer,
            GameActionCommandDto cmd,
            GameActionResultDto ticket,
            EmpireCompleteHumanView before,
            EmpireCompleteHumanView after)
        {
            object? res = VerifyMethod.Invoke(null, new object[] { viewer, cmd, ticket, before, after });
            Assert(res is ValueTuple<OrderOutcomeKind, string>, "Unexpected VerifySimulationStateDiffOutcome return type.");
            return ((OrderOutcomeKind, string))res!;
        }

        private static EmpireCompleteHumanView BuildGrievanceView(int frame) => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = 1, Turn = 87, SandboxFrame = frame,
                GameId = "sr18-g", LoadId = "sr18-l", BridgeVersion = "0.6.20",
                WorldWidth = 12, WorldHeight = 10, WorldWrap = true,
                NumberOfMajorEmpires = 4, IsAlive = true,
                KnownFameStandings = Enumerable.Range(0, 4).Select(i => new FameStandingDto
                {
                    EmpireIndex = i, IsSelf = i == 1, IsAlive = true, EmpireName = "E" + i, Rank = i + 1
                }).ToList()
            },
            Diplomacy = new DiplomacyCompleteState
            {
                GrievanceViewerEmpireIndex = 1,
                MajorRelations = new()
                {
                    new()
                    {
                        OtherEmpireIndex = 2, OtherIsAlive = true, OtherEmpireName = "Partner",
                        DiplomaticState = "Peace", OtherEraIndex = 1,
                        GrievanceOpportunities = new()
                        {
                            new() { Action = "RenounceGrievance", GrievanceIndex = 8, TurnObserved = 10, GrievanceType = "BorderFriction", IsAvailable = true, FailureFlags = "None", NumberOfUsableGrievances = 1 }
                        }
                    }
                },
                Grievances = new()
                {
                    new()
                    {
                        AggrievedEmpireIndex = 1, OffenderEmpireIndex = 2, Index = 8, TurnCreated = 10,
                        Status = "Active", GrievanceType = "BorderFriction", TargetTerritoryIndex = 13,
                        TargetGainType = "Territory", Renounced = false, OverridedByDemand = false
                    }
                }
            }
        };

        private static EmpireCompleteHumanView BuildGiftView(int frame, bool withStartButton) => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = 0, Turn = 296, SandboxFrame = frame,
                GameId = "sr18-gift-g", LoadId = "sr18-gift-l", BridgeVersion = "0.6.20",
                NumberOfMajorEmpires = 4, IsAlive = true,
                KnownFameStandings = Enumerable.Range(0, 4).Select(i => new FameStandingDto
                {
                    EmpireIndex = i, IsSelf = i == 0, IsAlive = true, EmpireName = "E" + i, Rank = i + 1
                }).ToList()
            },
            Diplomacy = new DiplomacyCompleteState
            {
                MajorRelations = new()
                {
                    new()
                    {
                        OtherEmpireIndex = 1, OtherIsAlive = true, IsFullyKnown = true, DiplomaticState = "Peace",
                        AvailableActions = withStartButton
                            ? new() { new() { Action = "StartToFillGiftProposition", IsAvailable = true, CanAfford = true, FailureFlags = "None" } }
                            : new()
                    }
                },
                PendingGifts = new()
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
