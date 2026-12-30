using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-21 Diplomacy SF-12 (gift legacy guard), SF-14 (DiplomaticBadges), and SF-15 (GrievanceTiming int.MaxValue) suite:
    /// - SR21-SocDiplo-1 (SF-12): TryVerifyLegacyDiplomacyDiff rejects gift cancel/refuse/accept count-drop heuristic when SupportsLiveOrders is true OR OrderType is blank, while preserving legacy replay with non-blank OrderType.
    /// - SR21-SocDiplo-2 (SF-14): ReputationLine preserves 0 and positive turns left, maps int.MaxValue to (permanent), and suppresses negative/null RemainingTurns sentinels.
    /// - SR21-SocDiplo-3 (SF-15): GrievanceTiming maps MaxDuration/RemainingTurns int.MaxValue to permanent and negative sentinels to unknown / Expiration unknown while keeping finite values verbatim.
    /// - SR21-SocDiplo-4: Line-cap, pure-LF, zero-BOM, secret-free, and strict-gate purity checks across SR-21 owned files.
    /// </summary>
    public static class SR21SocDiploTests
    {
        private const int UnknownSentinel = 0 - 1;
        private const int PastSentinel = 0 - 297;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        private static readonly MethodInfo LegacyDipDiffMethod = typeof(SimulationOrderToolHandler).GetMethod(
            "TryVerifyLegacyDiplomacyDiff",
            BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("TryVerifyLegacyDiplomacyDiff not found.");

        public static void Register(Action<string, Action> run)
        {
            run("SR21-SocDiplo-1: SF-12 legacy gift count-drop heuristic fails closed on SupportsLiveOrders or blank OrderType", () =>
            {
                foreach (string op in new[] { "cancel", "refuse", "accept" })
                {
                    bool viewerIsInit = op == "cancel";
                    var cmd = new GameActionCommandDto
                    {
                        ActionId = "sr21-gift-" + op,
                        ActionType = "configure_gift",
                        Parameters = new Dictionary<string, string>
                        {
                            ["op"] = op,
                            ["otherEmpireIndex"] = "2"
                        }
                    };

                    // Live bridge (SupportsLiveOrders == true) must fail closed even with non-blank OrderType
                    var liveBefore = BuildGiftView("0.6.20", frame: 100, withGift: true, viewerIsInit: viewerIsInit);
                    var liveAfter = BuildGiftView("0.6.20", frame: 101, withGift: false, viewerIsInit: viewerIsInit);
                    var liveTicket = new GameActionResultDto { ActionId = cmd.ActionId, ActionType = cmd.ActionType, Succeeded = true, OrderType = "OrderDiplomaticAction" };
                    Assert(InvokeLegacyDipDiff(1, cmd, liveTicket, liveBefore, liveAfter) == null,
                        $"Live Bridge configure_gift({op}) must not verify via legacy count drop.");

                    // Legacy bridge with blank OrderType must fail closed
                    var legBefore = BuildGiftView("0.6.16", frame: 100, withGift: true, viewerIsInit: viewerIsInit);
                    var legAfter = BuildGiftView("0.6.16", frame: 101, withGift: false, viewerIsInit: viewerIsInit);
                    var blankTicket = new GameActionResultDto { ActionId = cmd.ActionId, ActionType = cmd.ActionType, Succeeded = true, OrderType = "" };
                    Assert(InvokeLegacyDipDiff(1, cmd, blankTicket, legBefore, legAfter) == null,
                        $"Blank OrderType configure_gift({op}) must not verify via legacy count drop.");

                    // Legacy bridge with explicit non-blank OrderType keeps existing archive replay path
                    var legTicket = new GameActionResultDto { ActionId = cmd.ActionId, ActionType = cmd.ActionType, Succeeded = true, OrderType = "OrderDiplomaticAction" };
                    var legResult = InvokeLegacyDipDiff(1, cmd, legTicket, legBefore, legAfter);
                    Assert(legResult.HasValue && legResult.Value.VerifiedOk,
                        $"Legacy replay configure_gift({op}) with non-blank OrderType must stay intact.");
                }
            });

            run("SR21-SocDiplo-2: SF-14 ReputationLine guards negative and int.MaxValue RemainingTurns while preserving 0 and positive", () =>
            {
                string Render(int? remaining)
                {
                    var v = BuildBaseView("0.6.20", frame: 200);
                    v.Diplomacy.OwnReputation = new DiplomaticReputation
                    {
                        Viewer = 1,
                        Owner = 1,
                        Turn = v.Meta.Turn,
                        DisplayState = "Self",
                        Badges = new() { new() { Name = "Hero", Level = 1, RemainingTurns = remaining } }
                    };
                    return EnginePanelInspector.ReputationLine(v);
                }

                string zero = Render(0);
                string pos = Render(5);
                string perm = Render(int.MaxValue);
                string negOne = Render(UnknownSentinel);
                string negOld = Render(PastSentinel);
                string missing = Render(null);

                Assert(zero.Contains("Hero Lv1 (0 turns left)", StringComparison.Ordinal) &&
                       pos.Contains("Hero Lv1 (5 turns left)", StringComparison.Ordinal) &&
                       perm.Contains("Hero Lv1 (permanent)", StringComparison.Ordinal) &&
                       !perm.Contains("2147483647", StringComparison.Ordinal) &&
                       negOne == "" &&
                       negOld == "" &&
                       missing == "- Your diplomatic badges · Hero Lv1",
                    $"Unexpected ReputationLine results:\n0={zero}\n5={pos}\nmax={perm}\n-1={negOne}\n-297={negOld}\nnull={missing}");
            });

            run("SR21-SocDiplo-3: SF-15 GrievanceTiming maps int.MaxValue to permanent and rejects negative sentinels", () =>
            {
                string maxPerm = EnginePanelInspector.GrievanceTiming(new GrievanceDto { TurnCreated = 12, MaxDuration = int.MaxValue });
                string maxPermNegTurn = EnginePanelInspector.GrievanceTiming(new GrievanceDto { TurnCreated = UnknownSentinel, MaxDuration = int.MaxValue });
                string legacyPerm = EnginePanelInspector.GrievanceTiming(new GrievanceDto { TurnCreated = 12, RemainingTurns = int.MaxValue });
                string legacyNeg = EnginePanelInspector.GrievanceTiming(new GrievanceDto { TurnCreated = 12, RemainingTurns = UnknownSentinel });
                string maxNeg = EnginePanelInspector.GrievanceTiming(new GrievanceDto { TurnCreated = 12, MaxDuration = UnknownSentinel });
                string finiteMax = EnginePanelInspector.GrievanceTiming(new GrievanceDto { TurnCreated = 12, MaxDuration = 10 });
                string finiteLegacy = EnginePanelInspector.GrievanceTiming(new GrievanceDto { TurnCreated = 12, RemainingTurns = 5 });

                Assert(maxPerm == "Observed=T12, MaxDuration=permanent" &&
                       maxPermNegTurn == "Observed=unknown, MaxDuration=permanent" &&
                       legacyPerm == "TurnsLeft=`permanent`" &&
                       legacyNeg == "Expiration unknown" &&
                       maxNeg == "Expiration unknown" &&
                       finiteMax == "Observed=T12, MaxDuration=10" &&
                       finiteLegacy == "TurnsLeft=`5`",
                    $"Unexpected GrievanceTiming results: {maxPerm} | {maxPermNegTurn} | {legacyPerm} | {legacyNeg} | {maxNeg} | {finiteMax} | {finiteLegacy}");
            });

            run("SR21-SocDiplo-4: Owned SR-21 files obey line caps, pure LF, zero BOM, secret-free, and strict purity", () =>
            {
                string repo = FindRepoRoot();
                var files = new (string Rel, int MaxLines)[]
                {
                    ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/SocietyAndDiplomacyDiffVerifier.Diplomacy.cs", 1000),
                    ("src/HumankindArena.CliHost/Panels/DiplomaticBadges.cs", 1000),
                    ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.Minor.cs", 1000),
                    ("src/HumankindArena.Orchestrator/Tests/SR21SocDiploTests.cs", 1000)
                };

                var banned = new[]
                {
                    (Name: "null-coalesce-zero", Rx: new Regex(@"\?\?\s*0\b")),
                    (Name: "null-coalesce-max", Rx: new Regex(@"\?\?\s*int\.MaxValue\b")),
                    (Name: "empty-catch", Rx: new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}")),
                    (Name: "zero-arg-gvod", Rx: new Regex(@"\.GetValueOrDefault\(\s*\)")),
                    (Name: "secret-prefix", Rx: new Regex(@"sk-" + "st-"))
                };

                foreach (var (rel, maxLines) in files)
                {
                    string full = Path.Combine(repo, rel.Replace('/', Path.DirectorySeparatorChar));
                    Assert(File.Exists(full), $"Missing file: {rel}");
                    byte[] bytes = File.ReadAllBytes(full);
                    Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                        $"{rel} must have zero UTF-8 BOM.");
                    string text = Utf8NoBom.GetString(bytes);
                    Assert(!text.Contains('\r'), $"{rel} must use pure LF line endings.");
                    string[] lines = text.Split('\n');
                    int lineCount = text.EndsWith("\n", StringComparison.Ordinal) ? lines.Length - 1 : lines.Length;
                    Assert(lineCount <= maxLines, $"{rel} has {lineCount} lines (cap {maxLines}).");

                    foreach (var (name, rx) in banned)
                        Assert(!rx.IsMatch(text), $"{rel} violated strict gate ({name}).");

                    string negAssign = "= " + "-1";
                    for (int i = 0; i < lines.Length; i++)
                    {
                        if (lines[i].Contains(negAssign, StringComparison.Ordinal) &&
                            !lines[i].TrimStart().StartsWith("//", StringComparison.Ordinal))
                        {
                            Assert(false, $"{rel}:{i + 1} introduced forbidden literal assignment token.");
                        }
                    }
                }
            });
        }

        private static (bool VerifiedOk, string Feedback)? InvokeLegacyDipDiff(
            int empireIndex,
            GameActionCommandDto cmd,
            GameActionResultDto ticket,
            EmpireCompleteHumanView before,
            EmpireCompleteHumanView after)
        {
            object? res = LegacyDipDiffMethod.Invoke(null, new object[]
            {
                empireIndex, cmd, ticket, before, after, cmd.Parameters, cmd.ActionType
            });
            return res == null ? null : ((bool VerifiedOk, string Feedback))res;
        }

        private static EmpireCompleteHumanView BuildBaseView(string bridgeVersion, int frame) => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = 1,
                Turn = 120,
                SandboxFrame = frame,
                GameId = "sr21-g",
                LoadId = "sr21-l",
                BridgeVersion = bridgeVersion,
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = Enumerable.Range(0, 4).Select(i => new FameStandingDto
                {
                    EmpireIndex = i,
                    IsSelf = i == 1,
                    IsAlive = true,
                    EmpireName = "E" + i,
                    Rank = i + 1
                }).ToList()
            },
            Diplomacy = new DiplomacyCompleteState()
        };

        private static EmpireCompleteHumanView BuildGiftView(string bridgeVersion, int frame, bool withGift, bool viewerIsInit)
        {
            var v = BuildBaseView(bridgeVersion, frame);
            v.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherIsAlive = true,
                IsFullyKnown = true,
                DiplomaticState = "Peace"
            });
            if (withGift)
            {
                v.Diplomacy.PendingGifts.Add(new GiftPropositionDto
                {
                    GiftPropositionIndex = 3,
                    IsInitiator = viewerIsInit,
                    InitiatorEmpireIndex = viewerIsInit ? 1 : 2,
                    OtherEmpireIndex = viewerIsInit ? 2 : 1,
                    Status = "Proposed",
                    ProposedAtTurn = 120,
                    MoneyExact = 50m,
                    MoneyCurrent = 50f
                });
            }
            return v;
        }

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
