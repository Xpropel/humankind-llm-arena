using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-07 Diplomacy Part B (AA[104] RefuseDemands / StallForTime bundle verification):
/// - SR07-DiploMinors-1: RefuseDemands accepts unchanged Invalid-only incoming bundles per
///   DiplomaticRelation.HasDemandsAgainstMe IL (DemandIndexesCount > 0), while rejecting wrong
///   refuser, unchanged crisis status, unknown status, mutated ConversionGain, and war state.
/// - SR07-DiploMinors-2: RefuseDemands verifies mixed Valid+Invalid bundles strictly and rejects
///   dropped Invalid companions or mutated Valid terms.
/// - SR07-DiploMinors-3: StallForTime verifies unchanged Invalid-only incoming bundles on
///   HasStalled false -> true and rejects unchanged HasStalled.
/// - SR07-DiploMinors-4: PendingOrUnverified diagnostics name the exact failing sub-predicate
///   and DiplomacyAndMinorExtractor.Propositions.cs reads live L1 Crisis fields.
/// - SR07-DiploMinors-5: Hygiene checks on DemandActionDiffVerifier.cs and SR07DiploMinorsTests.cs.
/// </summary>
public static class SR07DiploMinorsTests
{
    public static void Register(Action<string, Action> run)
    {
        static EmpireCompleteHumanView MakeView(int frame, bool war = false, string crisis = "OnGoing", int? refuser = null, bool stalled = false, bool demandSourcesRead = true)
        {
            var meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20",
                GameId = "sr07-refuse-g",
                LoadId = "sr07-refuse-l",
                EmpireIndex = 3,
                NumberOfMajorEmpires = 4,
                Turn = 253,
                SandboxFrame = frame,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 3, IsSelf = true },
                    new() { EmpireIndex = 2, IsSelf = false }
                }
            };
            string state = war ? "War" : "Peace";
            return new EmpireCompleteHumanView
            {
                Meta = meta,
                UnavailableSections = new List<string>(),
                Diplomacy = new DiplomacyCompleteState
                {
                    GrievanceViewerEmpireIndex = 3,
                    MajorRelations = new List<MajorDiplomaticRelationDto>
                    {
                        new()
                        {
                            OtherEmpireIndex = 2,
                            OtherIsAlive = true,
                            IsFullyKnown = true,
                            DiplomaticState = state,
                            IsAtWar = war,
                            WarScoreStatus = war ? "Direct" : "None",
                            Conflict = new EmbassyConflictDto
                            {
                                ViewerEmpireIndex = 3,
                                PartnerEmpireIndex = 2,
                                RelationState = state,
                                EffectiveState = state,
                                CrisisStatus = crisis,
                                LastRefuserEmpireIndex = refuser,
                                HasStalled = stalled,
                                MustAnswerEnforcedDemand = false,
                                DemandSourcesRead = demandSourcesRead
                            }
                        }
                    },
                    Demands = new List<DemandDto>()
                }
            };
        }

        static DemandDto MakeIncoming(TurnMetaAndVictoryState meta, int nativeSlot, string status, decimal money = 500m, decimal? conversionGain = null)
        {
            var d = new DemandDto
            {
                InitiatorEmpireIndex = 2,
                TargetEmpireIndex = 3,
                TurnCreated = 248,
                GrievanceType = "BorderTension",
                GrievanceCount = 1,
                TargetGainType = "Money",
                TargetTerritoryIndex = -1,
                MoneyValue = (float)money,
                MoneyValueExact = money,
                Status = status,
                ConversionGain = conversionGain.HasValue ? (float)conversionGain.Value : null,
                ConversionGainExact = conversionGain
            };
            Assert(DemandIdentity.Bind(meta, d, nativeSlot, "sr07-refuse-secret"), "Failed to bind incoming DemandDto.");
            return d;
        }

        static GameActionCommandDto MakeCmd(EmpireCompleteHumanView before, string action) => new()
        {
            ActionId = "sr07-aa104-" + action,
            ActionType = "diplomatic_action",
            Parameters = new Dictionary<string, string>
            {
                ["action"] = action,
                ["otherEmpireIndex"] = "2",
                ["review"] = DemandBundle.Review(before.Meta, before.Diplomacy.Demands, 2, action)
            }
        };

        static (OrderOutcomeKind Outcome, string Feedback) Verify(
            EmpireCompleteHumanView before,
            EmpireCompleteHumanView after,
            GameActionCommandDto cmd) =>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                3,
                cmd,
                new GameActionResultDto
                {
                    ActionId = cmd.ActionId,
                    ActionType = cmd.ActionType,
                    OrderType = "OrderDiplomaticAction",
                    OrderResponse = "Valid",
                    PostOrderResponse = "Valid",
                    Succeeded = true,
                    IsTimeout = false
                },
                before,
                after);

        run("SR07-DiploMinors-1: RefuseDemands accepts unchanged Invalid-only bundle and rejects invalid transitions", () =>
        {
            var before = MakeView(frame: 1400, crisis: "OnGoing");
            var after = MakeView(frame: 1401, crisis: "DemandRefused", refuser: 3);
            before.Diplomacy.Demands.Add(MakeIncoming(before.Meta, 4, "Invalid", 500m, 100m));
            after.Diplomacy.Demands.Add(MakeIncoming(after.Meta, 4, "Invalid", 500m, 100m));
            var cmd = MakeCmd(before, "RefuseDemands");

            var ok = Verify(before, after, cmd);
            Assert(ok.Outcome == OrderOutcomeKind.Applied && ok.Feedback.Contains("Status=Invalid", StringComparison.Ordinal),
                "Expected Applied for unchanged Invalid-only RefuseDemands bundle, got: " + ok.Outcome + " " + ok.Feedback);

            // Wrong refuser must stay PendingOrUnverified with diagnostic reason.
            after.Diplomacy.MajorRelations[0].Conflict!.LastRefuserEmpireIndex = 2;
            var wrongRefuser = Verify(before, after, cmd);
            Assert(wrongRefuser.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   wrongRefuser.Feedback.Contains("last refuser is 2", StringComparison.Ordinal),
                "Wrong refuser must stay PendingOrUnverified with reason: " + wrongRefuser.Feedback);

            // Unchanged crisis status must stay PendingOrUnverified with diagnostic reason.
            after.Diplomacy.MajorRelations[0].Conflict!.CrisisStatus = "OnGoing";
            after.Diplomacy.MajorRelations[0].Conflict!.LastRefuserEmpireIndex = null;
            var sameCrisis = Verify(before, after, cmd);
            Assert(sameCrisis.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   sameCrisis.Feedback.Contains("crisis status is OnGoing", StringComparison.Ordinal),
                "Unchanged CrisisStatus must stay PendingOrUnverified with reason: " + sameCrisis.Feedback);

            // Mutated ConversionGain must stay PendingOrUnverified.
            after.Diplomacy.MajorRelations[0].Conflict!.CrisisStatus = "DemandRefused";
            after.Diplomacy.MajorRelations[0].Conflict!.LastRefuserEmpireIndex = 3;
            after.Diplomacy.Demands[0].ConversionGainExact = 150m;
            after.Diplomacy.Demands[0].ConversionGain = 150f;
            var mutated = Verify(before, after, cmd);
            Assert(mutated.Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Mutated ConversionGainExact on Invalid demand must stay PendingOrUnverified.");

            // Unrecognized status must fail closed.
            var badBefore = MakeView(frame: 1400, crisis: "OnGoing");
            var badAfter = MakeView(frame: 1401, crisis: "DemandRefused", refuser: 3);
            badBefore.Diplomacy.Demands.Add(MakeIncoming(badBefore.Meta, 4, "CorruptStatus", 500m));
            badAfter.Diplomacy.Demands.Add(MakeIncoming(badAfter.Meta, 4, "CorruptStatus", 500m));
            Assert(Verify(badBefore, badAfter, MakeCmd(badBefore, "RefuseDemands")).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Unrecognized demand status must stay PendingOrUnverified.");

            // War state must fail closed.
            var warBefore = MakeView(frame: 1400, war: true, crisis: "OnGoing");
            var warAfter = MakeView(frame: 1401, war: true, crisis: "DemandRefused", refuser: 3);
            warBefore.Diplomacy.Demands.Add(MakeIncoming(warBefore.Meta, 4, "Invalid", 500m, 100m));
            warAfter.Diplomacy.Demands.Add(MakeIncoming(warAfter.Meta, 4, "Invalid", 500m, 100m));
            Assert(Verify(warBefore, warAfter, MakeCmd(warBefore, "RefuseDemands")).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "RefuseDemands during War must stay PendingOrUnverified.");
        });

        run("SR07-DiploMinors-2: RefuseDemands verifies mixed Valid+Invalid bundles strictly", () =>
        {
            var before = MakeView(frame: 1410, crisis: "OnGoing");
            var after = MakeView(frame: 1411, crisis: "DemandRefused", refuser: 3);
            before.Diplomacy.Demands.Add(MakeIncoming(before.Meta, 1, "Valid", 300m));
            before.Diplomacy.Demands.Add(MakeIncoming(before.Meta, 2, "Invalid", 500m, 75m));
            after.Diplomacy.Demands.Add(MakeIncoming(after.Meta, 1, "Valid", 300m));
            after.Diplomacy.Demands.Add(MakeIncoming(after.Meta, 2, "Invalid", 500m, 75m));
            var cmd = MakeCmd(before, "RefuseDemands");

            Assert(Verify(before, after, cmd).Outcome == OrderOutcomeKind.Applied,
                "Mixed unchanged Valid+Invalid bundle must verify Applied.");

            // Dropping the Invalid companion row must fail closed.
            after.Diplomacy.Demands.RemoveAt(1);
            Assert(Verify(before, after, cmd).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Dropped Invalid companion row must stay PendingOrUnverified.");

            // Restoring Invalid and mutating Valid term must fail closed.
            after.Diplomacy.Demands.Add(MakeIncoming(after.Meta, 2, "Invalid", 500m, 75m));
            after.Diplomacy.Demands[0].MoneyValueExact = 350m;
            after.Diplomacy.Demands[0].MoneyValue = 350f;
            Assert(Verify(before, after, cmd).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Mutated Valid term in mixed bundle must stay PendingOrUnverified.");
        });

        run("SR07-DiploMinors-3: StallForTime verifies unchanged Invalid-only bundle", () =>
        {
            var before = MakeView(frame: 1420, crisis: "OnGoing", stalled: false);
            var after = MakeView(frame: 1421, crisis: "OnGoing", stalled: true);
            before.Diplomacy.Demands.Add(MakeIncoming(before.Meta, 6, "Invalid", 400m, 50m));
            after.Diplomacy.Demands.Add(MakeIncoming(after.Meta, 6, "Invalid", 400m, 50m));
            var cmd = MakeCmd(before, "StallForTime");

            Assert(Verify(before, after, cmd).Outcome == OrderOutcomeKind.Applied,
                "StallForTime on unchanged Invalid-only bundle must verify Applied.");

            after.Diplomacy.MajorRelations[0].Conflict!.HasStalled = false;
            var unchanged = Verify(before, after, cmd);
            Assert(unchanged.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   unchanged.Feedback.Contains("HasStalled False -> False", StringComparison.Ordinal),
                "Unchanged HasStalled must stay PendingOrUnverified with diagnostic reason: " + unchanged.Feedback);
        });

        run("SR07-DiploMinors-4: Pending diagnostics and live L1 Crisis read guard AA[104] regression", () =>
        {
            var before = MakeView(frame: 1430, crisis: "OnGoing");
            var sameFrame = MakeView(frame: 1430, crisis: "DemandRefused", refuser: 3);
            before.Diplomacy.Demands.Add(MakeIncoming(before.Meta, 4, "Valid", 300m));
            sameFrame.Diplomacy.Demands.Add(MakeIncoming(sameFrame.Meta, 4, "Valid", 300m));
            var frameRes = Verify(before, sameFrame, MakeCmd(before, "RefuseDemands"));
            Assert(frameRes.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   frameRes.Feedback.StartsWith("PENDING [Unverified]:", StringComparison.Ordinal) &&
                   frameRes.Feedback.Contains("sandbox frame did not advance", StringComparison.Ordinal),
                "Same-frame RefuseDemands diagnostic mismatch: " + frameRes.Feedback);

            var badSources = MakeView(frame: 1431, crisis: "DemandRefused", refuser: 3, demandSourcesRead: false);
            badSources.Diplomacy.Demands.Add(MakeIncoming(badSources.Meta, 4, "Valid", 300m));
            var srcRes = Verify(before, badSources, MakeCmd(before, "RefuseDemands"));
            Assert(srcRes.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                   srcRes.Feedback.Contains("demand sources incomplete", StringComparison.Ordinal),
                "DemandSourcesRead=false diagnostic mismatch: " + srcRes.Feedback);

            string repo = FindRepoRoot();
            string prop = ReadRepo(repo, "src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.Propositions.cs");
            Assert(prop.Contains("FiStateCrisis", StringComparison.Ordinal) &&
                   prop.Contains("relDto.Conflict.CrisisStatus = live.CrisisStatus;", StringComparison.Ordinal) &&
                   prop.Contains("relDto.Conflict.LastRefuserEmpireIndex =", StringComparison.Ordinal),
                "Propositions.cs must refresh Conflict.CrisisStatus and LastRefuserEmpireIndex directly from live L1 Crisis.");
        });

        run("SR07-DiploMinors-5: Owned SR-07 diplomacy files satisfy line caps, pure LF, zero BOM, and strict purity", () =>
        {
            string repo = FindRepoRoot();
            var files = new (string Rel, int MaxLines, bool Production)[]
            {
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/DemandActionDiffVerifier.cs", 970, true),
                ("src/HumankindArena.Orchestrator/Tests/SR07DiploMinorsTests.cs", 400, false)
            };

            foreach (var entry in files)
            {
                string full = Path.Combine(repo, entry.Rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), "Missing file: " + entry.Rel);
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    entry.Rel + " must not contain UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), entry.Rel + " must use pure LF.");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= entry.MaxLines,
                    entry.Rel + " has " + lines + " lines (cap " + entry.MaxLines + ").");

                string raw = Encoding.UTF8.GetString(bytes);
                string code = StripCommentsAndStrings(raw);
                Assert(CountDelta(code, '{', '}') == 0 &&
                       CountDelta(code, '(', ')') == 0 &&
                       CountDelta(code, '[', ']') == 0,
                    entry.Rel + " has unbalanced delimiters.");

                if (entry.Production)
                {
                    Assert(!Regex.IsMatch(code, @"\?\?\s*0\b"), entry.Rel + " must not use ?? 0.");
                    Assert(!Regex.IsMatch(code, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}"), entry.Rel + " must not contain empty catch.");
                    string noComments = Regex.Replace(raw, @"//[^\r\n]*|/\*.*?\*/", string.Empty, RegexOptions.Singleline);
                    Assert(!Regex.IsMatch(noComments, @"\.GetValueOrDefault\(\s*\)"), entry.Rel + " must not call zero-arg GetValueOrDefault().");
                }
            }
        });
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

    private static int CountDelta(string code, char open, char close)
    {
        int depth = 0;
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] == open) depth++;
            else if (code[i] == close) depth--;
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
            throw new InvalidOperationException("SR07-DiploMinors assertion failed: " + message);
    }
}
