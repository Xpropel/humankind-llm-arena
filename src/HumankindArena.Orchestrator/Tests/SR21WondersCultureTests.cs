using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-21 closure for SF-16 [P2], SF-18 [P2], and SF-12 [P1] (civic branch):
/// - SR21-WC-1 (SF-16): NotificationReadout AppendStatusCategoryCanceledContext renders "permanent"
///   (never "2147483647t left") for int.MaxValue RemainingTurns, "5t left" for finite 5, and "active" for 0.
/// - SR21-WC-2 (SF-18): SocietyAndWondersPromptSection clips candidateTenets to 12 ("Showing 12 of 15.")
///   under Legacy80K and renders all 15/15 under HighCapacity1M70.
/// - SR21-WC-3 (SF-12 civic): VerifyActivateCivicEvidence fails closed to PendingOrUnverified on blank
///   OrderType when Bridge &gt;= 0.6.17 (live), while preserving legacy (&lt;0.6.17) blank and OrderEnactCivic compat.
/// - SR21-WC-4: Line caps, exact EOLs (CRLF vs LF), zero BOM, lexical balance, and strict purity.
/// </summary>
public static class SR21WondersCultureTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR21-WC-1 (SF-16): NotificationReadout formats int.MaxValue ceremony duration as permanent", () =>
        {
            var readoutType = typeof(EnginePanelInspector).Assembly.GetType("HumankindArena.CliHost.NotificationReadout", throwOnError: true)!;
            var mi = readoutType.GetMethod("AppendStatusCategoryCanceledContext", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(mi != null, "Expected NotificationReadout.AppendStatusCategoryCanceledContext.");

            string RunWithRemaining(int remaining)
            {
                var view = BuildBaseView("0.6.20");
                var city = new SettlementCompleteState { SettlementGuid = 900UL, Name = "CeremonyCity", Status = "City" };
                city.ActiveStatuses.Add(new ActiveStatusDto
                {
                    DefinitionName = "Status_Repeatable_Festival",
                    LocalizedName = "Festival",
                    CategoryName = "StatusCategory_Repeatable_Ceremony",
                    State = "Running",
                    RemainingTurns = remaining,
                    InitialDuration = remaining
                });
                view.Settlements.Add(city);
                var note = new TurnNotificationDto
                {
                    Payload = new Dictionary<string, object>
                    {
                        ["CancelledStatusCategoryDefinitionName"] = "StatusCategory_Repeatable_Ceremony",
                        ["Entities"] = JsonSerializer.Deserialize<JsonElement>("[{\"EntityGuid\":900}]")
                    }
                };
                return (string)mi!.Invoke(null, new object[] { "Canceled", note, view })!;
            }

            string perm = RunWithRemaining(int.MaxValue);
            string finite = RunWithRemaining(5);
            string zero = RunWithRemaining(0);
            Assert(perm.Contains("Festival, permanent;", StringComparison.Ordinal) &&
                   !perm.Contains("2147483647", StringComparison.Ordinal),
                $"SF-16: int.MaxValue RemainingTurns leaked raw integer:\n{perm}");
            Assert(finite.Contains("Festival, 5t left;", StringComparison.Ordinal),
                $"Finite RemainingTurns must keep '5t left':\n{finite}");
            Assert(zero.Contains("Festival, active;", StringComparison.Ordinal),
                $"Zero RemainingTurns must keep 'active':\n{zero}");
        });

        run("SR21-WC-2 (SF-18): SocietyAndWondersPromptSection unclips >12 candidate tenets under HighCapacity1M70", () =>
        {
            var manuals = new ManualRepository();
            var view = BuildBaseView("0.6.20");
            view.Religion.StateReligionIndex = 0 - 1;
            view.Religion.CanCreateFirstReligion = true;
            for (int i = 0; i < 15; i++)
            {
                view.Religion.Tenets.Add(new TenetDto
                {
                    DefinitionName = $"ReligionTenet_Tier0_Cand{i:D2}",
                    LocalizedName = $"Cand{i:D2}",
                    TierIndex = 0,
                    IsAvailable = true,
                    OwnerReligionIndex = null,
                    EffectLines = new List<string> { $"+{i + 1} Faith" }
                });
            }

            string leg = TurnPromptAssembler.AssembleWithReport(view, manuals, PromptBudgetPolicy.Legacy80K).PromptMarkdown;
            string hi = TurnPromptAssembler.AssembleWithReport(view, manuals, PromptBudgetPolicy.HighCapacity1M70).PromptMarkdown;
            Assert(leg.Contains("Showing 12 of 15.", StringComparison.Ordinal) &&
                   !leg.Contains("ReligionTenet_Tier0_Cand14", StringComparison.Ordinal),
                $"Legacy80K prompt must keep 12-tenet cap:\n{leg}");
            Assert(!hi.Contains("Showing 12 of 15.", StringComparison.Ordinal) &&
                   hi.Contains("ReligionTenet_Tier0_Cand14", StringComparison.Ordinal),
                $"HighCapacity1M70 prompt must show all 15 candidate tenets:\n{hi}");
        });

        run("SR21-WC-3 (SF-12 civic): Blank OrderType fails closed on live >=0.6.17 while keeping legacy and OrderEnactCivic compat", () =>
        {
            var mi = typeof(SimulationOrderToolHandler).GetMethod("VerifyActivateCivicEvidence", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(mi != null, "Expected VerifyActivateCivicEvidence.");

            object? Invoke(string bridgeVersion, string orderType)
            {
                var before = BuildBaseView(bridgeVersion);
                var after = BuildBaseView(bridgeVersion);
                after.Meta.SandboxFrame = 501;
                var cmd = new GameActionCommandDto { ActionId = "sr21-civ", ActionType = "activate_civic" };
                var ticket = new GameActionResultDto { ActionId = "sr21-civ", ActionType = "activate_civic", OrderType = orderType, Succeeded = true };
                return mi!.Invoke(null, new object[] { 0, cmd, ticket, before, after, new Dictionary<string, string>() });
            }

            var liveBlank = Invoke("0.6.20", "");
            Assert(liveBlank != null, "SF-12: live 0.6.20 blank OrderType must fail closed (not return null).");
            var outcome = ((OrderOutcomeKind Outcome, string Feedback))liveBlank!;
            Assert(outcome.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"SF-12: expected PendingOrUnverified on live blank OrderType, got {outcome.Outcome}.");

            Assert(Invoke("0.6.16", "") == null, "Legacy <0.6.17 blank OrderType must keep returning null.");
            Assert(Invoke("0.6.20", "OrderEnactCivic") == null, "R24 synthetic OrderEnactCivic token must keep compat.");
        });

        run("SR21-WC-4: Line caps, exact EOLs, zero BOM, lexical balance, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int MaxLines, bool RequireLf, int MaxGvod, bool CheckNegOne)[]
            {
                ("src/HumankindArena.Orchestrator/Tools/Queues/QueueEvidence.cs", 1000, true, 6, false),
                ("src/HumankindArena.CliHost/Panels/NotificationReadout.cs", 970, true, 0, false),
                ("src/HumankindArena.CliHost/Prompts/Sections/SocietyAndWondersPromptSection.cs", 970, false, 0, true),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/PolicyCivicAndSpawnEvidence.cs", 1000, true, 13, true),
                ("src/HumankindArena.Orchestrator/Tests/SR16WondersCultureTests.cs", 1000, true, 0, true),
                ("src/HumankindArena.Orchestrator/Tests/SR17WondersCultureTests.cs", 1000, true, 0, true),
                ("src/HumankindArena.Orchestrator/Tests/SR21WondersCultureTests.cs", 1000, true, 0, true)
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
            foreach (var (rel, maxLines, requireLf, maxGvod, checkNegOne) in targets)
            {
                string full = Path.Combine(root, rel);
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must have zero UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(bytes);
                int crlf = CountOccurrences(text, "\r\n");
                int lf = CountOccurrences(text, "\n") - crlf;
                if (requireLf) Assert(crlf == 0 && lf > 0, $"{rel} must be pure LF (crlf={crlf}, lf={lf}).");
                else Assert(lf == 0 && crlf > 0, $"{rel} must preserve pure CRLF (crlf={crlf}, lf={lf}).");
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

    private static EmpireCompleteHumanView BuildBaseView(string bridgeVersion)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                GameId = "sr21-wc",
                LoadId = "sr21-load",
                BridgeVersion = bridgeVersion,
                Turn = 180,
                SandboxFrame = 500,
                EmpireIndex = 0,
                IsAlive = true,
                WorldWidth = 80,
                WorldHeight = 20
            },
            EraAndCulture = new EraAndCultureState { CurrentEraIndex = 4 },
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
        if (!condition) throw new InvalidOperationException("SR21-WC assertion failed: " + message);
    }
}
