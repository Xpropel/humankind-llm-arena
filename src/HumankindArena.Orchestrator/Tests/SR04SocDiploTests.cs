using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-04 Society &amp; Diplomacy verification suite:
/// - SR04-SocDiplo-1 (R04 negatives): RenounceGrievance rejects same-frame, missing row (incl. natural
///   expiry on complete frame), incomplete section, changed identity/territory/money, OverridedByDemand,
///   Renounced=false, linked demand, wrong load/game, and unrelated third-party changes.
/// - SR04-SocDiplo-2 (R04 positive): RenounceGrievance confirms Applied only on advancing complete frame
///   with matching target identity, explicit Renounced terminal state, and valid 0.6.20 ticket.
/// - SR04-SocDiplo-3 (OrderVerificationPolling): PollNextFrameOrderAsync never exits early on same-frame
///   or incomplete grievance_action snapshots and continues until a valid advancing Renounced frame arrives.
/// - SR04-SocDiplo-4: ViewPanel.cs:170 wires highCapacity into LiveLateTelemetryPanel.ReadLateTelemetry;
///   DiplomacyAndMinorExtractor.Minors.cs clears pre-sort Rank = -1.
/// - SR04-SocDiplo-5: Line caps, pure LF, zero BOM, balanced braces, and strict-gate purity.
/// </summary>
public static class SR04SocDiploTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR04-SocDiplo-1 (R04): RenounceGrievance rejects all 11 unverified/mismatched/missing-row scenarios", () =>
        {
            const int viewer = 0;
            const int other = 2;
            var cmd = BuildRenounceCmd("sr04-ren-1", other, 8);
            var ticket = BuildValidTicket(cmd);
            var before = BuildGrievanceView(viewer, other, frame: 500);

            var negatives = new (string Name, Action<EmpireCompleteHumanView> Mutate)[]
            {
                ("PresentSameFrame", v =>
                {
                    v.Meta.SandboxFrame = 500;
                    MarkRenounced(v.Diplomacy.Grievances[0]);
                }),
                ("GoneSameFrame", v =>
                {
                    v.Meta.SandboxFrame = 500;
                    v.Diplomacy.Grievances.Clear();
                }),
                ("GoneIncomplete", v =>
                {
                    v.UnavailableSections.Add("Domain3.Diplomacy");
                    v.Diplomacy.Grievances.Clear();
                }),
                ("GoneCompleteNaturalExpiry", v =>
                {
                    v.Diplomacy.Grievances.Clear();
                }),
                ("ChangedTargetTerritory", v =>
                {
                    MarkRenounced(v.Diplomacy.Grievances[0]);
                    v.Diplomacy.Grievances[0].TargetTerritoryIndex = 77;
                }),
                ("ChangedGainMoney", v =>
                {
                    MarkRenounced(v.Diplomacy.Grievances[0]);
                    v.Diplomacy.Grievances[0].MoneyValueExact = 999m;
                }),
                ("OverridedByDemandTrue", v =>
                {
                    MarkRenounced(v.Diplomacy.Grievances[0]);
                    v.Diplomacy.Grievances[0].OverridedByDemand = true;
                }),
                ("RenouncedFlagFalse", v =>
                {
                    v.Diplomacy.Grievances[0].Status = "Renounced";
                    v.Diplomacy.Grievances[0].Renounced = false;
                    v.Diplomacy.Grievances[0].OverridedByDemand = false;
                }),
                ("StillLinkedDemand", v =>
                {
                    MarkRenounced(v.Diplomacy.Grievances[0]);
                    v.Diplomacy.Grievances[0].LinkedDemandIndex = 12;
                }),
                ("WrongLoadId", v =>
                {
                    MarkRenounced(v.Diplomacy.Grievances[0]);
                    v.Meta.LoadId = "other-load";
                }),
                ("ThirdPartyOnlyChange", v =>
                {
                    v.Diplomacy.Grievances.Add(new GrievanceDto
                    {
                        Index = 99,
                        AggrievedEmpireIndex = 3,
                        OffenderEmpireIndex = 1,
                        GrievanceType = "Trespassing",
                        Status = "Renounced",
                        Renounced = true,
                        OverridedByDemand = false,
                        TurnCreated = 190
                    });
                })
            };

            foreach (var entry in negatives)
            {
                var after = BuildGrievanceView(viewer, other, frame: 501);
                entry.Mutate(after);
                var result = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(viewer, cmd, ticket, before, after);
                Assert(result.Outcome == OrderOutcomeKind.PendingOrUnverified,
                    entry.Name + " must remain PendingOrUnverified, got " + result.Outcome + ": " + result.Feedback);
            }
        });

        run("SR04-SocDiplo-2 (R04): RenounceGrievance confirms Applied only on strict advancing Renounced state and valid ticket", () =>
        {
            const int viewer = 0;
            const int other = 2;
            var cmd = BuildRenounceCmd("sr04-ren-ok", other, 8);
            var ticket = BuildValidTicket(cmd);
            var before = BuildGrievanceView(viewer, other, frame: 500);
            var after = BuildGrievanceView(viewer, other, frame: 501);
            MarkRenounced(after.Diplomacy.Grievances[0]);

            var ok = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(viewer, cmd, ticket, before, after);
            Assert(ok.Outcome == OrderOutcomeKind.Applied &&
                   ok.Feedback.Contains("Active -> Renounced", StringComparison.Ordinal),
                "Valid advancing Renounced grievance must return Applied: " + ok.Feedback);

            var badOrderType = BuildValidTicket(cmd);
            badOrderType.OrderType = "OrderExecuteGrievanceActionBatch";
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(viewer, cmd, badOrderType, before, after).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Wrong OrderType must stay PendingOrUnverified.");

            var missingPost = BuildValidTicket(cmd);
            missingPost.PostOrderResponse = "";
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(viewer, cmd, missingPost, before, after).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Missing PostOrderResponse on 0.6.20 must stay PendingOrUnverified.");
        });

        run("SR04-SocDiplo-3: PollNextFrameOrderAsync never stops early on same-frame or incomplete grievance_action", () =>
        {
            const int viewer = 0;
            const int other = 2;
            var cmd = BuildRenounceCmd("sr04-poll", other, 8);
            var ticket = BuildValidTicket(cmd);
            var before = BuildGrievanceView(viewer, other, frame: 500);

            var sameFrame = BuildGrievanceView(viewer, other, frame: 500);
            MarkRenounced(sameFrame.Diplomacy.Grievances[0]);
            var advancing = BuildGrievanceView(viewer, other, frame: 501);
            MarkRenounced(advancing.Diplomacy.Grievances[0]);

            int reads = 0;
            var polled = SimulationOrderToolHandler.PollNextFrameOrderAsync(
                viewer, cmd, ticket, before, sameFrame,
                (_, _) => { reads++; return Task.FromResult(advancing); },
                () => false,
                CancellationToken.None,
                maxPolls: 4, maxWaitMs: 2000, postAdvanceExtraChecks: 1).GetAwaiter().GetResult();
            Assert(reads >= 1 && polled.Meta.SandboxFrame == 501 &&
                   SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(viewer, cmd, ticket, before, polled).Outcome == OrderOutcomeKind.Applied,
                "Polling must advance past same-frame Renounced before returning Applied (reads=" + reads + ", frame=" + polled.Meta.SandboxFrame + ").");

            var incompleteGone = BuildGrievanceView(viewer, other, frame: 501);
            incompleteGone.UnavailableSections.Add("Domain3.Diplomacy");
            incompleteGone.Diplomacy.Grievances.Clear();
            var completeGone = BuildGrievanceView(viewer, other, frame: 502);
            completeGone.Diplomacy.Grievances.Clear();
            int missingReads = 0;
            var polledMissing = SimulationOrderToolHandler.PollNextFrameOrderAsync(
                viewer, cmd, ticket, before, incompleteGone,
                (_, _) => { missingReads++; return Task.FromResult(completeGone); },
                () => false,
                CancellationToken.None,
                maxPolls: 3, maxWaitMs: 2000, postAdvanceExtraChecks: 1).GetAwaiter().GetResult();
            Assert(missingReads >= 1 &&
                   SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(viewer, cmd, ticket, before, polledMissing).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Missing grievance row across polling must stay PendingOrUnverified.");
        });

        run("SR04-SocDiplo-4: ViewPanel.cs:170 wires highCapacity and Minors.cs removes pre-sort Rank = -1", () =>
        {
            string repo = FindRepoRoot();
            string vp = ReadRepo(repo, "src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.ViewPanel.cs");
            Assert(vp.Contains("LiveLateTelemetryPanel.ReadLateTelemetry(view, tab!.Trim(), targetId!.Trim(), args.GetValueOrDefault(\"page\"), ResolvePanelHighCapacity(ctx));", StringComparison.Ordinal),
                "ViewPanel.cs must pass ResolvePanelHighCapacity(ctx) to 5-param LiveLateTelemetryPanel.ReadLateTelemetry.");

            string minors = ReadRepo(repo, "src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.Minors.cs");
            Assert(!Regex.IsMatch(StripCommentsAndStrings(minors), @"\bRank\s*=\s*-1\b") &&
                   minors.Contains("Rank = 0,", StringComparison.Ordinal),
                "DiplomacyAndMinorExtractor.Minors.cs must initialize pre-sort Rank = 0 instead of Rank = -1.");
        });

        run("SR04-SocDiplo-5: Owned SR-04 files obey line caps, pure LF, zero BOM, balanced braces, and strict purity", () =>
        {
            string repo = FindRepoRoot();
            var files = new (string Rel, int MaxLines)[]
            {
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/DemandActionDiffVerifier.cs", 970),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/OrderVerificationPolling.cs", 970),
                ("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.ViewPanel.cs", 550),
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.Minors.cs", 970),
                ("src/HumankindArena.Orchestrator/Tests/SR04SocDiploTests.cs", 970)
            };

            string[] badPatterns =
            {
                @"\?\?\s*0\b",
                @"\?\?\s*int\.MaxValue\b",
                @"\bcatch\s*\{\s*\}"
            };

            foreach (var entry in files)
            {
                string full = Path.Combine(repo, entry.Rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), "Missing file: " + entry.Rel);
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    entry.Rel + " must not have UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                Assert(!raw.Contains('\r'), entry.Rel + " must use pure LF.");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= entry.MaxLines,
                    entry.Rel + " has " + lines + " lines (cap " + entry.MaxLines + ").");
                string code = StripCommentsAndStrings(raw);
                Assert(CountBraces(code) == 0, entry.Rel + " has unbalanced braces.");
                if (!entry.Rel.EndsWith("SR04SocDiploTests.cs", StringComparison.Ordinal))
                {
                    foreach (string pat in badPatterns)
                        Assert(!Regex.IsMatch(code, pat), entry.Rel + " matches forbidden strict pattern: " + pat);
                    string noComments = Regex.Replace(raw, @"//[^\r\n]*|/\*.*?\*/", string.Empty, RegexOptions.Singleline);
                    Assert(!Regex.IsMatch(noComments, @"\.GetValueOrDefault\(\s*\)"),
                        entry.Rel + " must not call zero-arg Nullable.GetValueOrDefault().");
                }
            }
        });
    }

    private static GameActionCommandDto BuildRenounceCmd(string id, int other, int grievanceIndex) => new()
    {
        ActionId = id,
        ActionType = "grievance_action",
        Parameters = new Dictionary<string, string>
        {
            ["otherEmpireIndex"] = other.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["grievanceIndex"] = grievanceIndex.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["action"] = "RenounceGrievance"
        }
    };

    private static GameActionResultDto BuildValidTicket(GameActionCommandDto cmd) => new()
    {
        ActionId = cmd.ActionId,
        ActionType = cmd.ActionType,
        Succeeded = true,
        OrderType = "OrderExecuteGrievanceAction",
        OrderResponse = "Valid",
        PostOrderResponse = "Valid"
    };

    private static void MarkRenounced(GrievanceDto g)
    {
        g.Status = "Renounced";
        g.Renounced = true;
        g.OverridedByDemand = false;
        g.LinkedDemandIndex = -1;
    }

    private static EmpireCompleteHumanView BuildGrievanceView(int viewer, int other, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            BridgeVersion = "0.6.20",
            GameId = "sr04-r04-g",
            LoadId = "sr04-r04-l",
            EmpireIndex = viewer,
            NumberOfMajorEmpires = 4,
            Turn = 203,
            SandboxFrame = frame,
            IsAlive = true,
            KnownFameStandings = new List<FameStandingDto>
            {
                new FameStandingDto { EmpireIndex = other, IsAlive = true }
            }
        },
        UnavailableSections = new List<string>(),
        Diplomacy = new DiplomacyCompleteState
        {
            GrievanceViewerEmpireIndex = viewer,
            MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new MajorDiplomaticRelationDto
                {
                    OtherEmpireIndex = other,
                    IsFullyKnown = true,
                    OtherIsAlive = true,
                    DiplomaticState = "Peace"
                }
            },
            Demands = new List<DemandDto>(),
            Grievances = new List<GrievanceDto>
            {
                new GrievanceDto
                {
                    Index = 8,
                    AggrievedEmpireIndex = viewer,
                    OffenderEmpireIndex = other,
                    GrievanceType = "BorderFriction",
                    Status = "Active",
                    Renounced = false,
                    OverridedByDemand = false,
                    LinkedDemandIndex = -1,
                    TurnCreated = 195,
                    MaxDuration = 30,
                    TargetGainType = "Territory",
                    TargetGainParamName = string.Empty,
                    TargetTerritoryIndex = 14,
                    TargetEntityGuid = 9001UL,
                    MoneyValue = 50f,
                    MoneyValueExact = 50m
                }
            }
        }
    };

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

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
            throw new InvalidOperationException("SR04-SocDiplo assertion failed: " + message);
    }
}
