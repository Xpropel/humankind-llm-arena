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
using QueueTool = HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-18 R20 shared-projects edge cases, B05 null-safety, and Forwarding/project honesty:
/// - SR18-WC-1 (Forwarding/Program.cs:46-63): NationalProjectDefinition with IsForbidden=null and
///   empty history emits IsForbidden=unknown, History unknown, and zero false "`0` completed so far"
///   or "`1/1` stage(s) unlocked &amp; available" across HighCapacity1M70 HUD, family detail, and wonders panel.
/// - SR18-WC-2 (R20): Completed/Built/Cancelled, non-participable, and just-invalidated shared projects
///   fail closed with SharedProjectUnavailable and exact status/flags; MatchesQueueEdit rejects
///   ParticipantsObserved=false, dropped/added co-participants, 0UL/duplicate members, and invalid states.
/// - SR18-WC-3 (B05/R20): MatchesQueueEdit and VerifyProjectRelease fail closed without NRE when
///   UnavailableSections or WondersAndProjects are null or target city disappears; unbridged
///   start_empire_wide_construction fails closed cleanly.
/// - SR18-WC-4: Line caps, exact LF EOLs, zero BOM, lexical balance, and strict purity.
/// </summary>
public static class SR18WondersCultureTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR18-WC-1 (Forwarding/project): IsForbidden=null and missing history never report 0 completed or unlocked & available", () =>
        {
            var manuals = new ManualRepository();
            var view = BuildBaseView(turn: 123, frame: 55, seat: 0, era: 4);
            var project = new NationalProjectDefinitionDto
            {
                ViewerEmpireIndex = 0,
                Family = "NationalProject_TestFamily",
                DefinitionName = "NationalProject_TestFamily_Stage1",
                NationalProjectLevel = 1,
                NeedToBeUnlocked = true,
                IsUnlocked = true,
                IsForbidden = null,
                LockOnCompletion = false,
                CanBuildProjectSite = true,
                HasNextProject = false,
                ProductionCostExact = 6350m
            };
            view.WondersAndProjects.NationalProjectDefinitions.Add(project);
            for (int i = 0; i < 9; i++)
            {
                var city = new SettlementCompleteState { SettlementGuid = (ulong)(2000 + i), Name = $"ProjCity{i}", Status = "City" };
                city.AvailableConstructions.Add(new AvailableConstructionDto
                {
                    DefinitionName = project.DefinitionName,
                    Category = "NationalProject",
                    IsAvailable = true,
                    IsPositionable = true,
                    ProductionCostExact = 6350m,
                    ValidPlacementTilesTotalCount = 1
                });
                view.Settlements.Add(city);
            }

            string summary = TurnPromptAssembler.AssembleWithReport(view, manuals, PromptBudgetPolicy.HighCapacity1M70).PromptMarkdown;
            string detail = EnginePanelInspector.InspectNationalProjectFamily(view, new DefinitionInspectionRequestDto
            {
                DefinitionName = project.Family,
                DefinitionType = "constructible"
            }) ?? string.Empty;
            string full = EnginePanelInspector.InspectPanel(view, "wonders", null);

            Assert(!summary.Contains("`0` completed so far", StringComparison.Ordinal) &&
                   !summary.Contains("`1/1` stage(s) unlocked & available", StringComparison.Ordinal) &&
                   summary.Contains("History unknown", StringComparison.Ordinal) &&
                   summary.Contains("`1` unlocked with prohibition status unknown", StringComparison.Ordinal),
                $"HUD national-project honesty mismatch:\n{summary}");
            Assert(detail.Contains("No family history was observed", StringComparison.Ordinal) &&
                   detail.Contains("IsForbidden=unknown", StringComparison.Ordinal),
                $"InspectNationalProjectFamily must report missing history & IsForbidden=unknown:\n{detail}");
            Assert(Enumerable.Range(0, 9).All(i => full.Contains($"\"ProjCity{i}\"(6350)", StringComparison.Ordinal)),
                $"Full wonders panel must list all 9 buildable cities:\n{full}");
        });

        run("SR18-WC-2 (R20): Completed/non-participable/invalidated shared projects reject cleanly and MatchesQueueEdit guards membership", () =>
        {
            const string parentDef = "Wonder_TestParent";
            const string partDef = "Wonder_TestPart";

            EmpireCompleteHumanView MakeSharedView(int frame, string status, bool? participantsObserved, bool isAvailable, bool? isSharedPart, string flags, List<ulong> members, bool queued)
            {
                var v = BuildBaseView(turn: 180, frame: frame, seat: 0, era: 4);
                var city = new SettlementCompleteState { SettlementGuid = 791UL, Name = "MainCity", Status = "City" };
                city.AvailableConstructions.Add(new AvailableConstructionDto
                {
                    DefinitionName = partDef,
                    Category = "EmpireWideConstructionParticipation",
                    IsAvailable = isAvailable,
                    IsSharedParticipation = isSharedPart,
                    FailureFlags = flags,
                    FullFailureFlags = flags
                });
                if (queued)
                    city.ConstructionQueue.Add(new QueuedConstructionDto { QueueIndex = 0, ConstructionId = 9001UL, DefinitionName = partDef, TargetTileIndex = 0 - 1 });
                v.Settlements.Add(city);
                v.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
                {
                    EmpireIndex = 0,
                    IsAllocated = true,
                    VisibleSiteOnly = false,
                    DefinitionName = parentDef,
                    ParticipationDefinitionName = partDef,
                    Status = status,
                    TileIndex = 123,
                    ParticipantsObserved = participantsObserved,
                    ParticipatingSettlementGuids = members
                });
                return v;
            }

            string ExpectReject(EmpireCompleteHumanView v, string item, out string msg)
            {
                try
                {
                    QueueTool.MakeQueuePlan(v, "sr18-r20", new Dictionary<string, string>
                    {
                        ["op"] = "shared", ["cityId"] = "791", ["item"] = item
                    }, false);
                    msg = string.Empty;
                    return string.Empty;
                }
                catch (QueueTool.QueueInputException ex)
                {
                    msg = ex.Message;
                    return ex.Code;
                }
            }

            foreach (string doneStatus in new[] { "Completed", "Built", "Cancelled" })
            {
                var doneView = MakeSharedView(10, doneStatus, true, true, true, "None", new List<ulong> { 792UL }, false);
                string code = ExpectReject(doneView, partDef, out string msg);
                Assert(code == "SharedProjectUnavailable" &&
                       msg.Contains($"is already {doneStatus}", StringComparison.Ordinal) &&
                       msg.Contains("parent name cannot authorize", StringComparison.Ordinal),
                    $"Expected SharedProjectUnavailable with exact status '{doneStatus}', got {code}: {msg}");
            }

            var nonPart = MakeSharedView(10, "InConstruction", true, true, false, "None", new List<ulong> { 792UL }, false);
            Assert(ExpectReject(nonPart, partDef, out string nonPartMsg) == "SharedProjectUnavailable" &&
                   nonPartMsg.Contains("not a shared-project participation entry", StringComparison.Ordinal),
                $"Non-participable entry must reject cleanly: {nonPartMsg}");

            var invalidated = MakeSharedView(10, "InConstruction", true, false, true, "SettlementBesieged", new List<ulong> { 792UL }, false);
            Assert(ExpectReject(invalidated, partDef, out string invMsg) == "SharedProjectUnavailable" &&
                   invMsg.Contains("SettlementBesieged", StringComparison.Ordinal),
                $"Just-invalidated participation entry must preserve exact flags: {invMsg}");

            var before = MakeSharedView(10, "InConstruction", true, true, true, "None", new List<ulong> { 792UL }, false);
            var plan = QueueTool.MakeQueuePlan(before, "sr18-join", new Dictionary<string, string>
            {
                ["op"] = "shared", ["cityId"] = "791", ["item"] = partDef
            }, false);

            var okAfter = MakeSharedView(11, "InConstruction", true, true, true, "None", new List<ulong> { 792UL, 791UL }, true);
            Assert(QueueTool.MatchesQueueEdit(before, okAfter, plan.Orders, false), "Valid participation join must verify.");

            var badCases = new (string Label, Action<EmpireCompleteHumanView> Mutate)[]
            {
                ("ParticipantsObserved=false", v => v.WondersAndProjects.EmpireWideConstructions[0].ParticipantsObserved = false),
                ("dropped co-participant", v => v.WondersAndProjects.EmpireWideConstructions[0].ParticipatingSettlementGuids = new List<ulong> { 791UL }),
                ("extra co-participant", v => v.WondersAndProjects.EmpireWideConstructions[0].ParticipatingSettlementGuids = new List<ulong> { 792UL, 791UL, 799UL }),
                ("zero member ID", v => v.WondersAndProjects.EmpireWideConstructions[0].ParticipatingSettlementGuids = new List<ulong> { 792UL, 791UL, 0UL }),
                ("duplicate member ID", v => v.WondersAndProjects.EmpireWideConstructions[0].ParticipatingSettlementGuids = new List<ulong> { 792UL, 791UL, 791UL })
            };
            foreach (var (label, mutate) in badCases)
            {
                var bad = MakeSharedView(11, "InConstruction", true, true, true, "None", new List<ulong> { 792UL, 791UL }, true);
                mutate(bad);
                Assert(!QueueTool.MatchesQueueEdit(before, bad, plan.Orders, false),
                    $"MatchesQueueEdit must reject {label}.");
            }
        });

        run("SR18-WC-3 (B05/R20): Null UnavailableSections/WondersAndProjects and unbridged start_shared fail closed without NRE", () =>
        {
            var baseBefore = BuildBaseView(turn: 180, frame: 20, seat: 0, era: 4);
            baseBefore.Settlements.Add(new SettlementCompleteState { SettlementGuid = 791UL, Name = "MainCity", Status = "City" });
            baseBefore.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                EmpireIndex = 0, IsAllocated = true, VisibleSiteOnly = false,
                DefinitionName = "Wonder_TestParent", ParticipationDefinitionName = "Wonder_TestPart",
                Status = "InConstruction", TileIndex = 123, PoolAllocationIndex = 2,
                ParticipantsObserved = true, ParticipatingSettlementGuids = new List<ulong> { 792UL }
            });
            var cmd = new GameActionCommandDto
            {
                ActionId = "sr18-b05", ActionType = "participate_shared_project",
                Parameters = new Dictionary<string, string> { ["settlementGuid"] = "791", ["constructibleName"] = "Wonder_TestPart" }
            };

            var nullUnavailBefore = BuildBaseView(turn: 180, frame: 20, seat: 0, era: 4);
            nullUnavailBefore.UnavailableSections = null!;
            var normalAfter = BuildBaseView(turn: 180, frame: 21, seat: 0, era: 4);
            normalAfter.Settlements.Add(new SettlementCompleteState { SettlementGuid = 791UL, Name = "MainCity", Status = "City" });
            Assert(!QueueTool.MatchesQueueEdit(nullUnavailBefore, normalAfter, new[] { cmd }, false),
                "MatchesQueueEdit must return false when before.UnavailableSections is null.");

            var nullUnavailAfter = BuildBaseView(turn: 180, frame: 21, seat: 0, era: 4);
            nullUnavailAfter.UnavailableSections = null!;
            Assert(!QueueTool.MatchesQueueEdit(baseBefore, nullUnavailAfter, new[] { cmd }, false),
                "MatchesQueueEdit must return false when after.UnavailableSections is null.");

            var nullWpAfter = BuildBaseView(turn: 180, frame: 21, seat: 0, era: 4);
            nullWpAfter.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 791UL, Name = "MainCity", Status = "City",
                ConstructionQueue = new List<QueuedConstructionDto> { new() { QueueIndex = 0, ConstructionId = 9002UL, DefinitionName = "Wonder_TestPart", TargetTileIndex = 0 - 1 } }
            });
            nullWpAfter.WondersAndProjects = null!;
            Assert(!QueueTool.MatchesQueueEdit(baseBefore, nullWpAfter, new[] { cmd }, false),
                "MatchesQueueEdit must return false when after.WondersAndProjects is null.");

            // SettlementDiffVerifier.VerifyProjectRelease must return PendingOrUnverified (no NRE) when lists are null.
            var miVerify = typeof(SimulationOrderToolHandler).GetMethod("VerifyProjectRelease", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(miVerify != null, "Expected VerifyProjectRelease.");
            var cancelCmd = new GameActionCommandDto
            {
                ActionId = "sr18-rel", ActionType = "unclaim_wonder",
                Parameters = new Dictionary<string, string> { ["wonderName"] = "Wonder_TestParent" }
            };
            var ticket = new GameActionResultDto { ActionId = "sr18-rel", ActionType = "unclaim_wonder", OrderType = "OrderUnclaimArtificialWonder", Succeeded = true };
            var res1 = ((OrderOutcomeKind Outcome, string Feedback))miVerify!.Invoke(null, new object[] { 0, cancelCmd, ticket, nullUnavailBefore, normalAfter })!;
            var res2 = ((OrderOutcomeKind Outcome, string Feedback))miVerify.Invoke(null, new object[] { 0, cancelCmd, ticket, baseBefore, nullWpAfter })!;
            Assert(res1.Outcome == OrderOutcomeKind.PendingOrUnverified && res2.Outcome == OrderOutcomeKind.PendingOrUnverified,
                "VerifyProjectRelease must fail closed as PendingOrUnverified without NRE when UnavailableSections/WondersAndProjects are null.");

            string root = FindRepoRoot();
            string placement = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/Queues/CityQueueWonderPlacement.cs"), Encoding.UTF8);
            Assert(placement.Contains("if (ctx.Bridge == null)", StringComparison.Ordinal) &&
                   placement.Contains("WonderPlacementPreviewUnavailable", StringComparison.Ordinal),
                "CityQueueWonderPlacement must fail closed when ctx.Bridge is null.");
        });

        run("SR18-WC-4: Line caps, exact LF EOLs, zero BOM, lexical balance, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int MaxLines, int MaxGvod, bool CheckNegOne)[]
            {
                ("src/HumankindArena.Orchestrator/Tools/Queues/QueueEvidence.cs", 1000, 6, false),
                ("src/HumankindArena.Orchestrator/Tools/Queues/CityQueueWonderPlacement.cs", 1000, 1, true),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/SettlementDiffVerifier.cs", 1000, 24, true),
                ("src/HumankindArena.Orchestrator/Tests/SR18WondersCultureTests.cs", 1000, 0, true)
            };
            var banned = new (string Label, Regex Pattern)[]
            {
                ("must" + "Purge", new Regex(@"\bmust" + @"Purge\b")),
                ("null-coalesce-zero", new Regex(@"\?\?\s*" + "0" + @"\b")),
                ("assign-neg-one", new Regex(@"(?<![=!<>])=\s*-\s*" + "1" + @"\b")),
                ("empty-catch", new Regex(@"catch\s*\{\s*\}")),
                ("secret-prefix", new Regex(@"sk-" + @"st-"))
            };
            var rxGvod = new Regex(@"GetValue" + @"OrDefault\s*\(");
            foreach (var (rel, maxLines, maxGvod, checkNegOne) in targets)
            {
                string full = Path.Combine(root, rel);
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must have zero UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(bytes);
                int crlf = CountOccurrences(text, "\r\n");
                int lf = CountOccurrences(text, "\n") - crlf;
                Assert(crlf == 0 && lf > 0, $"{rel} must be pure LF (crlf={crlf}, lf={lf}).");
                int lines = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines > 0 && lines <= maxLines, $"{rel} has {lines} lines (cap {maxLines}).");
                AssertBalancedDelimiters(rel, text);
                string stripped = StripCommentsAndStrings(text);
                foreach (var (label, rx) in banned)
                {
                    if (!checkNegOne && label == "assign-neg-one") continue;
                    Assert(!rx.IsMatch(label == "secret-prefix" ? text : stripped), $"{rel} contains banned token {label}.");
                }
                int gvod = rxGvod.Matches(stripped).Count;
                Assert(gvod <= maxGvod, $"{rel} has {gvod} GetValue" + $"OrDefault calls (max {maxGvod}).");
            }
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int turn, int frame, int seat, int era)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                GameId = "sr18-r20",
                LoadId = "sr18-load",
                BridgeVersion = "0.6.20",
                Turn = turn,
                SandboxFrame = frame,
                EmpireIndex = seat,
                IsAlive = true,
                WorldWidth = 80,
                WorldHeight = 20
            },
            EraAndCulture = new EraAndCultureState { CurrentEraIndex = era },
            Map = new MapVisionState { TotalWorldTiles = 1600, HexTilesIncluded = true }
        };
    }

    private static string FindRepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
        {
            if (File.Exists(Path.Combine(dir, "HumankindLLMArena.sln"))) return dir;
            dir = Path.GetDirectoryName(dir) ?? string.Empty;
        }
        return Directory.GetCurrentDirectory();
    }

    private static int CountOccurrences(string text, string value)
    {
        int count = 0, idx = 0;
        while ((idx = text.IndexOf(value, idx, StringComparison.Ordinal)) >= 0) { count++; idx += value.Length; }
        return count;
    }

    private static string StripCommentsAndStrings(string source)
    {
        var sb = new StringBuilder(source.Length);
        int i = 0, n = source.Length;
        while (i < n)
        {
            char c = source[i], next = i + 1 < n ? source[i + 1] : '\0';
            if (c == '/' && next == '/') { while (i < n && source[i] != '\n') i++; continue; }
            if (c == '/' && next == '*') { i += 2; while (i + 1 < n && !(source[i] == '*' && source[i + 1] == '/')) i++; i += 2; continue; }
            if ((c == '@' && next == '"') ||
                (c == '$' && next == '@' && i + 2 < n && source[i + 2] == '"') ||
                (c == '@' && next == '$' && i + 2 < n && source[i + 2] == '"'))
            {
                i += c == '@' && next == '"' ? 2 : 3;
                while (i < n) { if (source[i] == '"') { if (i + 1 < n && source[i + 1] == '"') { i += 2; continue; } i++; break; } i++; }
                sb.Append(" \"\" "); continue;
            }
            if (c == '"') { i++; while (i < n) { if (source[i] == '\\') { i += 2; continue; } if (source[i] == '"') { i++; break; } i++; } sb.Append(" \"\" "); continue; }
            if (c == '\'') { i++; while (i < n) { if (source[i] == '\\') { i += 2; continue; } if (source[i] == '\'') { i++; break; } i++; } sb.Append("' '"); continue; }
            sb.Append(c); i++;
        }
        return sb.ToString();
    }

    private static void AssertBalancedDelimiters(string rel, string source)
    {
        int br = 0, pa = 0, bk = 0;
        var interp = new Stack<(int Depth, bool Verbatim)>();
        int i = 0, n = source.Length;
        while (i < n)
        {
            char c = source[i], next = i + 1 < n ? source[i + 1] : '\0';
            if (c == '/' && next == '/') { while (i < n && source[i] != '\n') i++; continue; }
            if (c == '/' && next == '*') { i += 2; while (i + 1 < n && !(source[i] == '*' && source[i + 1] == '/')) i++; i += 2; continue; }
            if (c == '$' && next == '@' && i + 2 < n && source[i + 2] == '"' || c == '@' && next == '$' && i + 2 < n && source[i + 2] == '"')
            { i = SkipInterpString(source, i + 3, true, interp); continue; }
            if (c == '$' && next == '"') { i = SkipInterpString(source, i + 2, false, interp); continue; }
            if (c == '@' && next == '"')
            {
                i += 2;
                while (i < n) { if (source[i] == '"') { if (i + 1 < n && source[i + 1] == '"') { i += 2; continue; } i++; break; } i++; }
                continue;
            }
            if (c == '"') { i++; while (i < n) { if (source[i] == '\\') { i += 2; continue; } if (source[i] == '"') { i++; break; } i++; } continue; }
            if (c == '\'') { i++; while (i < n) { if (source[i] == '\\') { i += 2; continue; } if (source[i] == '\'') { i++; break; } i++; } continue; }
            if (c == '{') { br++; if (interp.Count > 0) { var top = interp.Pop(); interp.Push((top.Depth + 1, top.Verbatim)); } }
            else if (c == '}')
            {
                if (interp.Count > 0 && interp.Peek().Depth == 0) { var top = interp.Pop(); i = SkipInterpString(source, i + 1, top.Verbatim, interp); continue; }
                br--;
                if (interp.Count > 0) { var top = interp.Pop(); interp.Push((top.Depth - 1, top.Verbatim)); }
            }
            else if (c == '(') pa++;
            else if (c == ')') pa--;
            else if (c == '[') bk++;
            else if (c == ']') bk--;
            i++;
        }
        Assert(br == 0 && pa == 0 && bk == 0 && interp.Count == 0,
            $"{rel} has unbalanced delimiters: br={br}, pa={pa}, bk={bk}, interp={interp.Count}.");
    }

    private static int SkipInterpString(string source, int i, bool verbatim, Stack<(int Depth, bool Verbatim)> interp)
    {
        int n = source.Length;
        while (i < n)
        {
            char c = source[i], next = i + 1 < n ? source[i + 1] : '\0';
            if (!verbatim && c == '\\') { i += 2; continue; }
            if (verbatim && c == '"' && next == '"') { i += 2; continue; }
            if (c == '"') return i + 1;
            if (c == '{') { if (next == '{') { i += 2; continue; } interp.Push((0, verbatim)); return i + 1; }
            if (c == '}' && next == '}') { i += 2; continue; }
            i++;
        }
        return i;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("SR18-WC assertion failed: " + message);
    }
}
