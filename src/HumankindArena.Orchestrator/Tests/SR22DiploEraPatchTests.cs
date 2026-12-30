using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-22 Diplomacy feedback closure suite (diplo-era-eng, SR21-P1-2a / SR21-C BF#1):
    /// - SR22-DiploEra-1: FormatDiplomaticActionDestinationTag clarifies deferred/non-1:1 WS timing
    ///   for WithdrawDemands (positive and negative previews, compact and full) while omitting zero/null.
    /// - SR22-DiploEra-2: FormatPerEmpireDemandsLines appends the same honest WS timing note on
    ///   outbound demand rows when WithdrawDemands is ready with a non-zero preview (and omits on zero/null).
    /// - SR22-DiploEra-3: DemandActionDiffVerifier explains unchanged MyWS on WithdrawDemands with
    ///   positive or negative preview without claiming unverified DiplomaticMoralHelper.Register.
    /// - SR22-DiploEra-4: Line caps, pure LF, zero BOM, and zero secrets across SR-22 diplo-era-eng files.
    /// </summary>
    public static class SR22DiploEraPatchTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR22-DiploEra-1 (SR21-C BF#1): WithdrawDemands destination tag discloses deferred/non-1:1 WS delta", () =>
            {
                var pos = new DiplomaticActionOptionDto
                {
                    Action = "WithdrawDemands", IsAvailable = true, CanAfford = true, FailureFlags = "None",
                    HasWarSupportPreview = true, MyWarSupportGain = 5f, MyWarSupportGainExact = 5m
                };
                var neg = new DiplomaticActionOptionDto
                {
                    Action = "WithdrawDemands", IsAvailable = true, CanAfford = true, FailureFlags = "None",
                    HasWarSupportPreview = true, MyWarSupportGain = -3f, MyWarSupportGainExact = -3m
                };
                var zero = new DiplomaticActionOptionDto
                {
                    Action = "WithdrawDemands", IsAvailable = true, CanAfford = true, FailureFlags = "None",
                    HasWarSupportPreview = true, MyWarSupportGain = 0f, MyWarSupportGainExact = 0m
                };

                string posFull = EnginePanelInspector.FormatDiplomaticActionDestinationTag(pos, compact: false);
                string posCompact = EnginePanelInspector.FormatDiplomaticActionDestinationTag(pos, compact: true);
                string negTag = EnginePanelInspector.FormatDiplomaticActionDestinationTag(neg, compact: false);
                string zeroTag = EnginePanelInspector.FormatDiplomaticActionDestinationTag(zero, compact: false);

                const string expected = "WS delta may be deferred or cleared on CrisisStatus reset (not guaranteed immediate in-frame or 1:1 net on next turn)";
                Assert(posFull.Contains(expected, StringComparison.Ordinal) &&
                       posCompact.Contains(expected, StringComparison.Ordinal) &&
                       negTag.Contains(expected, StringComparison.Ordinal),
                    $"WithdrawDemands tag must warn on positive/negative WS preview in full and compact modes:\nfull={posFull}\ncompact={posCompact}\nneg={negTag}");
                Assert(!zeroTag.Contains("WS delta may be deferred", StringComparison.Ordinal),
                    "Zero WS preview must not emit deferred WS warning: " + zeroTag);
            });

            run("SR22-DiploEra-2 (SR21-C BF#1): Outbound demand row shows WithdrawDemands WS timing note only when non-zero", () =>
            {
                var v = BuildView(turn: 147, frame: 500, myWs: 77f, theirWs: 34f);
                v.Diplomacy.Demands.Add(new DemandDto
                {
                    Index = 0, InitiatorEmpireIndex = 0, TargetEmpireIndex = 2,
                    GrievanceType = "UnderMyInfluence", TargetGainType = "Territory",
                    TargetTerritoryIndex = 40, Status = "Valid", TurnCreated = 144
                });
                var withdraw = new DiplomaticActionOptionDto
                {
                    Action = "WithdrawDemands", IsAvailable = true, CanAfford = true, FailureFlags = "None",
                    HasWarSupportPreview = true, MyWarSupportGain = 5f, MyWarSupportGainExact = 5m
                };
                v.Diplomacy.MajorRelations[0].AvailableActions.Add(withdraw);

                string withPreview = string.Join("\n", EnginePanelInspector.FormatPerEmpireDemandsLines(v, v.Diplomacy.MajorRelations[0], "- "));
                Assert(withPreview.Contains("WithdrawDemands=available", StringComparison.Ordinal) &&
                       withPreview.Contains("preview MyWS=+5 may be deferred or cleared on CrisisStatus reset", StringComparison.Ordinal) &&
                       withPreview.Contains("not guaranteed immediate in-frame or 1:1 net on next turn", StringComparison.Ordinal),
                    "Outbound demand line must disclose deferred WithdrawDemands WS preview:\n" + withPreview);

                withdraw.MyWarSupportGain = 0f;
                withdraw.MyWarSupportGainExact = 0m;
                string withoutPreview = string.Join("\n", EnginePanelInspector.FormatPerEmpireDemandsLines(v, v.Diplomacy.MajorRelations[0], "- "));
                Assert(!withoutPreview.Contains("preview MyWS=", StringComparison.Ordinal),
                    "Zero WithdrawDemands WS preview must omit timing note:\n" + withoutPreview);
            });

            run("SR22-DiploEra-3 (SR21-C BF#1): WithdrawDemands diff clarifies unchanged MyWS vs positive/negative preview", () =>
            {
                foreach (decimal preview in new[] { 5m, -4m })
                {
                    var before = BuildView(turn: 147, frame: 500, myWs: 77f, theirWs: 34f);
                    var after = BuildView(turn: 147, frame: 506, myWs: 77f, theirWs: 34f);
                    // Use complete live identities for both signs of the preview.
                    before.Meta.GameId = after.Meta.GameId = "sr22-withdrawal";
                    before.Meta.SeatObservationSequence = 51;
                    after.Meta.SeatObservationSequence = 52;
                    before.Diplomacy.Demands.Add(new DemandDto
                    {
                        Index = 0, InitiatorEmpireIndex = 0, TargetEmpireIndex = 2,
                        GrievanceType = "UnderMyInfluence", TargetGainType = "Territory",
                        TargetTerritoryIndex = 40, Status = "Valid", TurnCreated = 144
                    });
                    before.Diplomacy.MajorRelations[0].AvailableActions.Add(new DiplomaticActionOptionDto
                    {
                        Action = "WithdrawDemands", IsAvailable = true, CanAfford = true, FailureFlags = "None",
                        HasWarSupportPreview = true, MyWarSupportGain = (float)preview, MyWarSupportGainExact = preview
                    });
                    before.Diplomacy.MajorRelations[0].Conflict = new EmbassyConflictDto { ViewerEmpireIndex = 0, PartnerEmpireIndex = 2, CrisisStatus = "OnGoing", DemandSourcesRead = true };
                    after.Diplomacy.MajorRelations[0].Conflict = new EmbassyConflictDto { ViewerEmpireIndex = 0, PartnerEmpireIndex = 2, CrisisStatus = "None", DemandSourcesRead = true };

                    string review = DemandBundle.Review(before.Meta, before.Diplomacy.Demands, 2, "WithdrawDemands");
                    Assert(review.Length == 64, "WithdrawDemands review token must be 64-char SHA-256 hex, got: " + review);
                    var cmd = new GameActionCommandDto
                    {
                        ActionId = preview > 0m ? "sr22-withdraw-pos" : "sr22-withdraw-neg",
                        ActionType = "diplomatic_action",
                        Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "2", ["action"] = "WithdrawDemands", ["review"] = review }
                    };
                    after.Diplomacy.MajorRelations[0].Conflict!.HasStalled = false;
                    after.Diplomacy.MajorRelations[0].Conflict!.MustAnswerEnforcedDemand = false;
                    var ticket = new GameActionResultDto { Succeeded = true, OrderType = "OrderDiplomaticAction",
                        ActionId = cmd.ActionId, ActionType = cmd.ActionType, PostOrderResponseValue = 1,
                        OrderResponse = "Valid", PostOrderResponse = "Valid" };
                    var (outcome, fb) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, after);
                    string expectedNum = preview > 0m ? "+5" : "-4";
                    Assert(outcome == OrderOutcomeKind.Applied &&
                           fb.Contains("WarSupport(E2): Mine=`77 -> 77`, Theirs=`34 -> 34`", StringComparison.Ordinal) &&
                           fb.Contains($"preview MyWS={expectedNum} did not apply immediately in-frame", StringComparison.Ordinal) &&
                           fb.Contains("not guaranteed 1:1 next turn", StringComparison.Ordinal) &&
                           !fb.Contains("DiplomaticMoralHelper.Register", StringComparison.Ordinal),
                        $"WithdrawDemands diff mismatch for preview={preview}: {outcome} | {fb}");
                    ticket.ActionId = "";
                    var (unknown, _) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, after);
                    Assert(unknown == OrderOutcomeKind.PendingOrUnverified, "An anonymous ticket cannot confirm withdrawal.");
                }
            });

            run("SR22-DiploEra-4: Line caps, pure LF, zero BOM, and zero secrets on SR-22 diplo-era-eng files", () =>
            {
                string root = FindRepoRoot();
                var targets = new (string Rel, int MaxLines)[]
                {
                    ("src/HumankindArena.CliHost/Panels/WarAndVassalPanels.cs", 970),
                    ("src/HumankindArena.CliHost/Panels/DemandResponses.cs", 400),
                    ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/DemandActionDiffVerifier.cs", 970),
                    ("src/HumankindArena.Orchestrator/Tests/SR22DiploEraPatchTests.cs", 300)
                };
                var secret = new Regex(@"sk-" + @"st-");
                foreach (var (rel, maxLines) in targets)
                {
                    byte[] raw = File.ReadAllBytes(Path.Combine(root, rel));
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), rel + " has UTF-8 BOM.");
                    string txt = Utf8NoBom.GetString(raw);
                    Assert(!txt.Contains('\r'), rel + " must stay pure LF.");
                    int count = txt.Split('\n').Length - (txt.EndsWith('\n') ? 1 : 0);
                    Assert(count <= maxLines, $"{rel} has {count}L > {maxLines}L cap.");
                    Assert(!secret.IsMatch(txt), rel + " matched secret prefix.");
                }
            });
        }

        private static EmpireCompleteHumanView BuildView(int turn, int frame, float myWs, float theirWs) => new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20",
                LoadId = "sr22-l",
                EmpireIndex = 0,
                Turn = turn,
                SandboxFrame = frame,
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto> { new() { EmpireIndex = 0, IsSelf = true }, new() { EmpireIndex = 2 } }
            },
            Economy = new EconomyAndResourcesState { MoneyStock = 500f, MoneyStockExact = 500m, InfluenceStock = 500f, InfluenceStockExact = 500m },
            Diplomacy = new DiplomacyCompleteState
            {
                GrievanceViewerEmpireIndex = 0,
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new()
                    {
                        OtherEmpireIndex = 2,
                        OtherEmpireName = "Peer2",
                        IsFullyKnown = true,
                        OtherIsAlive = true,
                        IsAtWar = false,
                        DiplomaticState = "Peace",
                        MyWarSupport = myWs,
                        TheirWarSupportKnown = true,
                        TheirWarSupport = theirWs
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
