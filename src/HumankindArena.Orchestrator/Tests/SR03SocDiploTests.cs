using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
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
/// SR-03 Society &amp; Diplomacy verification suite:
/// - SR03-SocDiplo-1: LiveLateTelemetryPanel.ReadLateTelemetry 5-param overload wires highCapacity
///   to LateSocietyEconomyPanels.FormatTransitNetwork while keeping legacy 4-param collapse.
/// - SR03-SocDiplo-2: LiveLateTelemetryPanel.TryParseDiplomacyExhaustionPeer uses nullable int?
///   with zero peer = -1 sentinel.
/// - SR03-SocDiplo-3: DiplomacyAndMinorExtractor.cs removes all 3 ?? 0 hits while preserving
///   count == 0 / pool.Length == 0 guard semantics and &lt;= 968L cap.
/// - SR03-SocDiplo-4: Diplomacy/Grievance/Minor/Religion extractors dynamically forward native enums
///   and FailureFlags against SR03_diplo_religion_minor_trade.il.txt.
/// - SR03-SocDiplo-5: Line caps, EOL consistency, zero BOM, balanced braces, strict purity.
/// - SR03-SocDiplo-6 (R25): Multi-tech research_queue batches report exact original batch indices
///   across 0/3 preflight fail, 2/3 mid-batch stop, 3/3 final stop, 3/3 pass, and 9/20 dependency pull.
/// </summary>
public static class SR03SocDiploTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR03-SocDiplo-1: LiveLateTelemetryPanel.ReadLateTelemetry wires highCapacity to FormatTransitNetwork", () =>
        {
            var view = BuildTransitView(8);

            var legacy = LiveLateTelemetryPanel.ReadLateTelemetry(view, "economy", "transit", null);
            Assert(legacy.Succeeded &&
                   legacy.Feedback.Contains("Failed/unreachable transit pairs (8)", StringComparison.Ordinal) &&
                   legacy.Feedback.Contains("(+2 more)", StringComparison.Ordinal) &&
                   !legacy.Feedback.Contains("Path=`Fail`", StringComparison.Ordinal),
                "4-param ReadLateTelemetry must preserve legacy >= 6 failed collapse:\n" + legacy.Feedback);

            var hi = LiveLateTelemetryPanel.ReadLateTelemetry(view, "economy", "transit", null, highCapacity: true);
            Assert(hi.Succeeded &&
                   !hi.Feedback.Contains("Failed/unreachable transit pairs", StringComparison.Ordinal) &&
                   !hi.Feedback.Contains("(+2 more)", StringComparison.Ordinal) &&
                   hi.Feedback.Contains("Path=`Fail`", StringComparison.Ordinal),
                "5-param ReadLateTelemetry(highCapacity: true) must render all 8 failed links verbatim:\n" + hi.Feedback);
            for (int i = 1; i <= 8; i++)
            {
                Assert(hi.Feedback.Contains("(t=`" + (10 + i).ToString(CultureInfo.InvariantCulture) + "`)", StringComparison.Ordinal),
                    "HighCapacity transit panel omitted link #" + i + ":\n" + hi.Feedback);
            }
        });

        run("SR03-SocDiplo-2: LiveLateTelemetryPanel uses nullable int? TryParseDiplomacyExhaustionPeer", () =>
        {
            string repo = FindRepoRoot();
            string src = ReadRepo(repo, "src/HumankindArena.Orchestrator/Tools/LiveLateTelemetryPanel.cs");
            string code = StripCommentsAndStrings(src);
            Assert(src.Contains("private static int? TryParseDiplomacyExhaustionPeer(string s)", StringComparison.Ordinal) &&
                   !Regex.IsMatch(code, @"\bpeer\s*=\s*-1\b") &&
                   !code.Contains("GetValueOrDefault(", StringComparison.Ordinal),
                "LiveLateTelemetryPanel.cs must use int? TryParseDiplomacyExhaustionPeer with zero peer = -1 or GetValueOrDefault.");

            Assert(LiveLateTelemetryPanel.IsLateTelemetrySelector("diplomacy", "e2:exhaustion"), "e2:exhaustion must be valid.");
            Assert(LiveLateTelemetryPanel.IsLateTelemetrySelector("diplomacy", "2:exhaustion"), "2:exhaustion must be valid.");
            Assert(!LiveLateTelemetryPanel.IsLateTelemetrySelector("diplomacy", "e-1:exhaustion"), "e-1:exhaustion must be rejected.");
            Assert(!LiveLateTelemetryPanel.IsLateTelemetrySelector("diplomacy", "abc:exhaustion"), "abc:exhaustion must be rejected.");
        });

        run("SR03-SocDiplo-3: DiplomacyAndMinorExtractor removes all ?? 0 hits cleanly", () =>
        {
            string repo = FindRepoRoot();
            string src = ReadRepo(repo, "src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs");
            string code = StripCommentsAndStrings(src);
            Assert(!Regex.IsMatch(code, @"\?\?\s*0\b"),
                "DiplomacyAndMinorExtractor.cs must have zero ?? 0 hits.");
            Assert(src.Contains("AISnapshots.World != null && AISnapshots.World.Territories != null && AISnapshots.World.Territories.Length > 0", StringComparison.Ordinal) &&
                   src.Contains("if (count<0 || (count>0 && (active.DemandIndexes==null || count>active.DemandIndexes.Length)))return false;", StringComparison.Ordinal) &&
                   src.Contains("if (count>pool.Length || (pool.Length>0 && (pool.Data==null || pool.Length>pool.Data.Length)))return false;", StringComparison.Ordinal),
                "DiplomacyAndMinorExtractor.cs must use explicit null/bounds checks preserving count==0 and pool.Length==0 semantics.");
        });

        run("SR03-SocDiplo-4: Extractors dynamically forward native enums and FailureFlags per SR03 IL dump", () =>
        {
            string repo = FindRepoRoot();
            string dip = ReadRepo(repo, "src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs");
            string rel = ReadRepo(repo, "src/HumankindLLMBridge/Extractors/DiplomacyRelationFacts.cs");
            string min = ReadRepo(repo, "src/HumankindLLMBridge/Extractors/MinorTreatyRules.cs");
            string reg = ReadRepo(repo, "src/HumankindLLMBridge/Extractors/ReligionTenetFacts.cs");

            Assert(dip.Contains("failures.ToString()", StringComparison.Ordinal) &&
                   dip.Contains("et.TradeFailureFlags.ToString()", StringComparison.Ordinal),
                "DiplomacyAndMinorExtractor must forward native DiplomaticActionFailureFlags and TradeFailureFlags verbatim.");
            Assert(rel.Contains("DiplomaticGrievanceAction.Count", StringComparison.Ordinal) &&
                   rel.Contains("AgreementCategory.Count", StringComparison.Ordinal) &&
                   rel.Contains("ConsulatActionFailureFlags.ToString()", StringComparison.Ordinal) &&
                   rel.Contains("flags.ToString()", StringComparison.Ordinal),
                "DiplomacyRelationFacts must iterate native enums and forward failure flags verbatim.");
            Assert(min.Contains("MinorTreaty.Count", StringComparison.Ordinal),
                "MinorTreatyRules must iterate MinorTreaty.Count dynamically.");
            Assert(reg.Contains("ReligionFailureFlags", StringComparison.Ordinal) &&
                   reg.Contains("flags?.ToString()", StringComparison.Ordinal) &&
                   reg.Contains("flags.Value.ToString()", StringComparison.Ordinal),
                "ReligionTenetFacts must forward native ReligionFailureFlags verbatim.");
        });

        run("SR03-SocDiplo-5: Owned SR-03 files obey line caps, EOL consistency, zero BOM, braces, and strict purity", () =>
        {
            string repo = FindRepoRoot();
            var files = new (string Rel, int MaxLines, bool RequireLf)[]
            {
                ("src/HumankindArena.Orchestrator/Tools/LiveLateTelemetryPanel.cs", 970, true),
                ("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs", 960, false),
                ("src/HumankindArena.Orchestrator/Tools/Queues/QueueExecution.cs", 980, true),
                ("src/HumankindArena.Orchestrator/Tools/Queues/ResearchQueueHandler.cs", 980, false),
                ("src/HumankindArena.Orchestrator/Tests/SR03SocDiploTests.cs", 970, true)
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
                    entry.Rel + " must not contain UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                if (entry.RequireLf)
                    Assert(!raw.Contains('\r'), entry.Rel + " must use pure LF.");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= entry.MaxLines,
                    entry.Rel + " has " + lines + " lines (cap " + entry.MaxLines + ").");
                string code = StripCommentsAndStrings(raw);
                Assert(CountBraces(code) == 0, entry.Rel + " has unbalanced braces.");
                if (!entry.Rel.EndsWith("SR03SocDiploTests.cs", StringComparison.Ordinal))
                {
                    foreach (string pat in badPatterns)
                        Assert(!Regex.IsMatch(code, pat), entry.Rel + " matches forbidden strict pattern: " + pat);
                    string noComments = Regex.Replace(raw, @"//[^\r\n]*|/\*.*?\*/", string.Empty, RegexOptions.Singleline);
                    Assert(!Regex.IsMatch(noComments, @"\.GetValueOrDefault\(\s*\)"),
                        entry.Rel + " must not call zero-arg Nullable.GetValueOrDefault().");
                }
            }
        });

        run("SR03-SocDiplo-6 (R25): research_queue reports exact batch indices across 0/3, 2/3, 3/3, pass, and 9/20 dependency pull", () =>
        {
            // 1. 0/3 preflight fail (item 2/3 already Completed) -> zero orders submitted.
            var preView = BuildResearchBatchView(3);
            preView.Technology.AllTechnologies[1].State = "Completed";
            var preCtx = new ToolSessionContext(preView.Meta.Turn, preView.Meta.EmpireIndex, new ArenaMatchConfig(), null!, new ManualRepository(), null!);
            string preJson = "{\"op\":\"add\",\"techs\":[\"Technology_T01\",\"Technology_T02\",\"Technology_T03\"]}";
            var preOut = new EditableQueueToolHandler().ExecuteAsync(
                preCtx,
                new LlmToolCall { Id = "r25-pre", Name = "research_queue", ArgumentsJson = preJson },
                TurnToolCatalog.AllSpecs["research_queue"],
                TurnToolCatalog.ParseArgumentsToStringMap("research_queue", preJson),
                preView,
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(!preOut.Succeeded && preOut.AuditedActions.Count == 0 &&
                   preOut.Feedback.Contains("Research selection 2/3", StringComparison.Ordinal) &&
                   preOut.Feedback.Contains("No order sent for this request.", StringComparison.Ordinal),
                "0/3 preflight fail mismatch:\n" + preOut.Feedback);

            // 2. 2/3 mid-batch stop (item 2 becomes Completed after item 1 applies).
            var midOut = RunResearchBatchScenario(
                BuildResearchBatchView(3),
                new[] { "Technology_T01", "Technology_T02", "Technology_T03" },
                afterApply: (after, appliedTech) =>
                {
                    if (appliedTech == "Technology_T01")
                        after.Technology.AllTechnologies.Single(n => n.DefinitionName == "Technology_T02").State = "Completed";
                });
            Assert(!midOut.Succeeded && midOut.AuditedActions.Count == 1 &&
                   midOut.AuditedActions[0].Res.OutcomeKind == OrderOutcomeKind.Applied &&
                   midOut.Feedback.Contains("request 2/3 (1 confirmed) Technology_T02.", StringComparison.Ordinal) &&
                   midOut.Feedback.Contains("Confirmed item 1 (1/3).", StringComparison.Ordinal) &&
                   midOut.Feedback.Contains("Stopped at item 2/3 Technology_T02 (not submitted):", StringComparison.Ordinal) &&
                   midOut.Feedback.Contains("Item 3 not submitted.", StringComparison.Ordinal) &&
                   midOut.Feedback.Contains("Attempted 1/3. Matched replies 1.", StringComparison.Ordinal) &&
                   !midOut.Feedback.Contains("1/1", StringComparison.Ordinal) &&
                   !midOut.Feedback.Contains("No order sent", StringComparison.Ordinal),
                "2/3 mid-batch stop mismatch:\n" + midOut.Feedback);

            // 3. 3/3 final stop (items 1-2 applied, item 3 becomes Completed before submit).
            var endOut = RunResearchBatchScenario(
                BuildResearchBatchView(3),
                new[] { "Technology_T01", "Technology_T02", "Technology_T03" },
                afterApply: (after, appliedTech) =>
                {
                    if (appliedTech == "Technology_T02")
                        after.Technology.AllTechnologies.Single(n => n.DefinitionName == "Technology_T03").State = "Completed";
                });
            Assert(!endOut.Succeeded && endOut.AuditedActions.Count == 2 &&
                   endOut.Feedback.Contains("request 3/3 (2 confirmed) Technology_T03.", StringComparison.Ordinal) &&
                   endOut.Feedback.Contains("Confirmed items 1-2 (2/3).", StringComparison.Ordinal) &&
                   endOut.Feedback.Contains("Stopped at item 3/3 Technology_T03 (not submitted):", StringComparison.Ordinal) &&
                   !endOut.Feedback.Contains("not submitted.", StringComparison.Ordinal) &&
                   endOut.Feedback.Contains("Attempted 2/3. Matched replies 2.", StringComparison.Ordinal) &&
                   !endOut.Feedback.Contains("1/1", StringComparison.Ordinal) &&
                   !endOut.Feedback.Contains("No order sent", StringComparison.Ordinal),
                "3/3 final stop mismatch:\n" + endOut.Feedback);

            // 4. 3/3 pass.
            var passOut = RunResearchBatchScenario(
                BuildResearchBatchView(3),
                new[] { "Technology_T01", "Technology_T02", "Technology_T03" },
                afterApply: null);
            Assert(passOut.Succeeded && passOut.AuditedActions.Count == 3 &&
                   passOut.Feedback.Contains("SUCCESS Queue edits confirmed. Attempted 3/3. Matched replies 3.", StringComparison.Ordinal),
                "3/3 pass mismatch:\n" + passOut.Feedback);

            // 5. 9/20 dependency pull (exact T202 R25 case: item 9 Technology_Era6_12 auto-pulls item 10 Technology_Era6_06).
            var techs20 = new string[20];
            for (int i = 0; i < 20; i++)
            {
                if (i == 8) techs20[i] = "Technology_Era6_12";
                else if (i == 9) techs20[i] = "Technology_Era6_06";
                else techs20[i] = "Technology_B" + (i + 1).ToString("D2", CultureInfo.InvariantCulture);
            }
            var depView = BuildResearchBatchViewByNames(techs20);
            var tech12 = depView.Technology.AllTechnologies.Single(n => n.DefinitionName == "Technology_Era6_12");
            tech12.State = "LockedByTechnology";
            tech12.Prerequisites = new List<string> { "Technology_Era6_06" };
            var depOut = RunResearchBatchScenario(
                depView,
                techs20,
                afterApply: (after, appliedTech) =>
                {
                    if (appliedTech == "Technology_Era6_12")
                        after.Technology.QueueConstraints.Add(new ResearchQueueLink { Parent = "Technology_Era6_06", Child = "Technology_Era6_12" });
                },
                autoPullParent: "Technology_Era6_06",
                autoPullChild: "Technology_Era6_12");
            Assert(!depOut.Succeeded && depOut.AuditedActions.Count == 9 &&
                   depOut.Feedback.Contains("request 10/20 (9 confirmed) Technology_Era6_06.", StringComparison.Ordinal) &&
                   depOut.Feedback.Contains("Confirmed items 1-9 (9/20).", StringComparison.Ordinal) &&
                   depOut.Feedback.Contains("Stopped at item 10/20 Technology_Era6_06 (not submitted):", StringComparison.Ordinal) &&
                   depOut.Feedback.Contains("already in the research queue", StringComparison.Ordinal) &&
                   depOut.Feedback.Contains("Items 11-20 not submitted.", StringComparison.Ordinal) &&
                   depOut.Feedback.Contains("Attempted 9/20. Matched replies 9.", StringComparison.Ordinal) &&
                   !depOut.Feedback.Contains("1/1", StringComparison.Ordinal) &&
                   !depOut.Feedback.Contains("No order sent", StringComparison.Ordinal),
                "9/20 dependency pull mismatch:\n" + depOut.Feedback);
        });
    }

    private static EmpireCompleteHumanView BuildResearchBatchView(int count)
    {
        var names = new string[count];
        for (int i = 0; i < count; i++)
            names[i] = "Technology_T" + (i + 1).ToString("D2", CultureInfo.InvariantCulture);
        return BuildResearchBatchViewByNames(names);
    }

    private static EmpireCompleteHumanView BuildResearchBatchViewByNames(string[] names)
    {
        var all = new List<TechnologyNodeDto>();
        for (int i = 0; i < names.Length; i++)
        {
            all.Add(new TechnologyNodeDto
            {
                DefinitionName = names[i],
                LocalizedName = names[i],
                EraIndex = 6,
                State = "Available",
                IsInQueue = false,
                IsEraLocked = false,
                Prerequisites = new List<string>()
            });
        }
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20",
                GameId = "sr03-r25-g",
                LoadId = "sr03-r25-l",
                EmpireIndex = 0,
                NumberOfMajorEmpires = 4,
                Turn = 202,
                SeatObservationSequence=100,CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMilliseconds(100),
                SandboxFrame = 100,
                IsAlive = true
            },
            UnavailableSections = new List<string>(),
            EraAndCulture = new EraAndCultureState { CurrentEraIndex = 6 },
            Technology = new TechnologyCompleteState
            {
                QueueObserved = true,
                QueueSource = ResearchVisibility.Department,
                QueueViewerEmpireIndex = 0,
                QueueConstraints = new List<ResearchQueueLink>(),
                Queue = new List<QueuedTechnologyDto>(),
                AllTechnologies = all
            }
        };
    }

    private static ToolProcessOutcome RunResearchBatchScenario(
        EmpireCompleteHumanView initial,
        string[] names,
        Action<EmpireCompleteHumanView, string>? afterApply,
        string? autoPullParent = null,
        string? autoPullChild = null)
    {
        var args = new Dictionary<string, string>
        {
            ["op"] = "add",
            ["techs"] = JsonSerializer.Serialize(names)
        };
        var plan = EditableQueueToolHandler.MakeQueuePlan(initial, "r25-call", args, research: true);
        return EditableQueueToolHandler.ExecuteSteps(
            initial,
            plan,
            check: (cur, cmd) =>
            {
                EditableQueueToolHandler.ValidateResearchAddStep(cur, cmd.Parameters["technologyName"]);
                return Task.CompletedTask;
            },
            submit: cmd => Task.FromResult(new GameActionResultDto
            {
                ActionId = cmd.ActionId,
                ActionType = cmd.ActionType,
                Succeeded = true,
                OrderType = "OrderEnqueueTechnology",
                OrderResponse = "Valid", PostOrderResponse="Valid", PostOrderResponseValue=1
            }),
            refresh: prev =>
            {
                string json = JsonSerializer.Serialize(prev);
                var next = JsonSerializer.Deserialize<EmpireCompleteHumanView>(json)!;
                next.Meta.SandboxFrame = prev.Meta.SandboxFrame + 1;
                next.Meta.SeatObservationSequence=next.Meta.SandboxFrame;next.Meta.CapturedAtUtc=prev.Meta.CapturedAtUtc.AddMilliseconds(1);
                string techName = plan.Orders[next.Technology.Queue.Count(q => q.DefinitionName != autoPullParent)].Parameters["technologyName"];
                if (techName == autoPullChild && autoPullParent != null &&
                    !next.Technology.Queue.Any(q => q.DefinitionName == autoPullParent))
                {
                    next.Technology.Queue.Add(new QueuedTechnologyDto { QueueIndex = next.Technology.Queue.Count, DefinitionName = autoPullParent });
                    next.Technology.AllTechnologies.Single(n => n.DefinitionName == autoPullParent).IsInQueue = true;
                }
                next.Technology.Queue.Add(new QueuedTechnologyDto { QueueIndex = next.Technology.Queue.Count, DefinitionName = techName });
                next.Technology.AllTechnologies.Single(n => n.DefinitionName == techName).IsInQueue = true;
                afterApply?.Invoke(next, techName);
                return Task.FromResult<EmpireCompleteHumanView?>(next);
            },
            CancellationToken.None).GetAwaiter().GetResult();
    }

    private static EmpireCompleteHumanView BuildTransitView(int failedCount)
    {
        var links = new List<TransitLineDto>();
        for (int i = 1; i <= failedCount; i++)
        {
            links.Add(new TransitLineDto
            {
                TransitKind = "PrimaryLandTransit",
                LeftTerritoryIndex = i,
                RightTerritoryIndex = 100 + i,
                LeftEndpointTileIndex = 10 + i,
                RightEndpointTileIndex = 200 + i,
                TransitConnexionFlags = "SameEmpire",
                PathResultStatus = "Fail",
                PathStepCount = null
            });
        }
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20",
                GameId = "sr03-transit-game",
                LoadId = "sr03-transit-load",
                EmpireIndex = 0,
                NumberOfMajorEmpires = 4,
                Turn = 203,
                SandboxFrame = 300,
                IsAlive = true
            },
            LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = 0,
                ExploredTransitLinks = links
            }
        };
    }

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
            throw new InvalidOperationException("SR03-SocDiplo assertion failed: " + message);
    }
}
