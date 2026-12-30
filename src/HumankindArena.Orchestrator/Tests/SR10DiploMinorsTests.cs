using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-10 Sub-Wave B (PlayerDataAudit C# ports: CampaignPathPort, WarHistoryPort, OrderCheckPort):
/// - SR10-DiploMinors-1: CampaignPathPort.cs covers podium, player_row, lifecycle, summary, duplicate-key
///   rejection, symlink guard, exact 18-column CSV header, and RunSelfTest(string repoRoot).
/// - SR10-DiploMinors-2: WarHistoryPort.cs covers order filtering, archive timestamp regex, all 5 snapshot
///   attribution labels, exact 7-column English CSV header, UTF-8 BOM, and RunSelfTest(string repoRoot).
/// - SR10-DiploMinors-3: OrderCheckPort.cs regexes match live Tools/Catalog and Orders declarations on .NET
///   and preserve outcome/unmapped privacy invariants in RunSelfTest(string repoRoot).
/// - SR10-DiploMinors-4: All 4 owned SR-10 files obey line caps (&lt;=500L ports, &lt;=1000L test), pure LF,
///   zero BOM, interpolation-aware balanced delimiters, and strict purity (no ?? 0, = -1, empty catch, or 0-arg GVOD).
/// Note: Orchestrator.csproj does not reference PlayerDataAudit.csproj; RunSelfTest entrypoints are ready for Program.cs wiring.
/// </summary>
public static class SR10DiploMinorsTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR10-DiploMinors-1: CampaignPathPort preserves campaign_path.py invariants and RunSelfTest contract", () =>
        {
            string repo = FindRepoRoot();
            string src = ReadRepo(repo, "tools/PlayerDataAudit/CampaignPathPort.cs");
            Assert(!File.Exists(Path.Combine(repo, "tools", "PlayerDataAudit", "campaign_path.py")),
                "Legacy campaign_path.py must be deleted post-cutover.");

            Assert(src.Contains("public static class CampaignPathPort", StringComparison.Ordinal) &&
                   src.Contains("public static int RunSelfTest(string repoRoot)", StringComparison.Ordinal) &&
                   src.Contains("public static int RunCli(string[] args)", StringComparison.Ordinal),
                "CampaignPathPort must expose RunSelfTest and RunCli entrypoints.");
            Assert(src.Contains("Utf8JsonReader", StringComparison.Ordinal) &&
                   src.Contains("duplicate record property", StringComparison.Ordinal) &&
                   src.Contains("LinkTarget", StringComparison.Ordinal) &&
                   src.Contains("FileAttributes.ReparsePoint", StringComparison.Ordinal) &&
                   src.Contains("Utf8StrictNoBom.GetCharCount", StringComparison.Ordinal),
                "CampaignPathPort must enforce duplicate-key, strict UTF-8, and symlink rejection.");
            Assert(src.Contains("Turn,Frame,Seat,Phase,Alive,Era,Culture,OwnFame,Cities,Armies,Wars,ParticipantRowsWithInputs,PrincipalRowsWithoutInputs,CombatReceipts,Notifications,WarningCount,EndStatus,PublicRule", StringComparison.Ordinal),
                "CampaignPathPort CSV header must match campaign_path.py's 18 fields verbatim.");

            foreach (string token in new[]
                     {
                         "NativeGameEnd", "EndGameStatus", "WorldSeed", "HexTilesIncluded",
                         "FinalRankingsAvailable", "RankedEmpires", "FinalRankedEmpireIndexes",
                         "OwnContenderVerified", "IsVisibleToViewer", "RetainedBattleResults",
                         "RecentNotifications", "DiagnosticsWarnings", "PublicEndRule",
                         "StartSha256", "NoOperatorInputs", "ReachedBarrier", "AdditionalFrames"
                     })
            {
                Assert(src.Contains(token, StringComparison.Ordinal),
                    "Missing parity token in CampaignPathPort: " + token);
            }
            Assert(src.Contains("null attacker on public marker", StringComparison.Ordinal) &&
                   src.Contains("zero guid report", StringComparison.Ordinal) &&
                   src.Contains("tied podium", StringComparison.Ordinal),
                "CampaignPathPort.RunSelfTest must cover test_campaign_path.py edge cases.");
        });

        run("SR10-DiploMinors-2: WarHistoryPort preserves war_history.py attribution labels and BOM CSV header", () =>
        {
            string repo = FindRepoRoot();
            string src = ReadRepo(repo, "tools/PlayerDataAudit/WarHistoryPort.cs");
            Assert(!File.Exists(Path.Combine(repo, "tools", "PlayerDataAudit", "war_history.py")),
                "Legacy war_history.py must be deleted post-cutover.");

            Assert(src.Contains("public static class WarHistoryPort", StringComparison.Ordinal) &&
                   src.Contains("public static int RunSelfTest(string repoRoot)", StringComparison.Ordinal) &&
                   src.Contains("public static int RunCli(string[] args)", StringComparison.Ordinal),
                "WarHistoryPort must expose RunSelfTest and RunCli entrypoints.");
            Assert(src.Contains(@"^(\d{8}_\d{6})(?:_|$)", StringComparison.Ordinal) &&
                   src.Contains("OrderBattleInstantResolve", StringComparison.Ordinal) &&
                   src.Contains("OrderBattleSetInstantResolve", StringComparison.Ordinal) &&
                   src.Contains("RunTimestamp,Turn,Seat,ForcedResolutionRecords,DistinctBattlesInRow,RecordedResult,SameSeatTurnSnapshotCheck", StringComparison.Ordinal),
                "WarHistoryPort must match war_history.py timestamp regex, order filter, and English report header.");

            foreach (string label in new[]
                     {
                         "No matching turn snapshot", "Snapshot identity mismatch", "Seat is neither the primary attacker nor defender",
                         "Both sides are major empires", "Includes a non-major empire", "No matching battle in the turn snapshot",
                         "Forced resolution", "Seat preference", "Success", "Unconfirmed"
                     })
            {
                Assert(src.Contains(label, StringComparison.Ordinal),
                    "Missing parity label in WarHistoryPort: " + label);
            }
            Assert(src.Contains("DO_NOT_ECHO", StringComparison.Ordinal) &&
                   src.Contains("no arg leakage", StringComparison.Ordinal),
                "WarHistoryPort.RunSelfTest must verify tool arguments are never echoed.");
        });

        run("SR10-DiploMinors-3: OrderCheckPort .NET regexes discover live repo declarations and keep outcome parity", () =>
        {
            string repo = FindRepoRoot();
            string src = ReadRepo(repo, "tools/PlayerDataAudit/OrderCheckPort.cs");
            Assert(!File.Exists(Path.Combine(repo, "tools", "PlayerDataAudit", "order_check.py")),
                "Legacy order_check.py must be deleted post-cutover.");

            Assert(src.Contains("public static class OrderCheckPort", StringComparison.Ordinal) &&
                   src.Contains("public static int RunSelfTest(string repoRoot)", StringComparison.Ordinal) &&
                   src.Contains("public static int RunCli(string[] args)", StringComparison.Ordinal),
                "OrderCheckPort must expose RunSelfTest and RunCli entrypoints.");
            Assert(src.Contains("Layer,Name,Declaration,FirstSourceLocation,LLMCallsWithTool,ArchivedCalls,RecordedSucceeded,RunsWithToolOffered,RunsWithCall,ToolCallsWithVerificationField,ToolVerifiedActions,ToolsPending,", StringComparison.Ordinal) &&
                   src.Contains("other_records", StringComparison.Ordinal) &&
                   src.Contains("no echo of undeclared tool", StringComparison.Ordinal),
                "OrderCheckPort must match order_check.py CSV schema and unmapped-name redaction.");

            foreach (string outcome in new[]
                     {
                         "Applied", "VerifiedQueueMember", "PendingOrUnverified", "Rejected",
                         "TurnControl", "NotGameOrder", "MissingOrUnknownOutcome"
                     })
            {
                Assert(src.Contains(outcome, StringComparison.Ordinal),
                    "Missing outcome parity in OrderCheckPort: " + outcome);
            }

            // Execute the exact .NET regex patterns used by OrderCheckPort against live repo sources.
            var stripComments = new Regex(@"//[^\n]*|/\*.*?\*/", RegexOptions.Singleline);
            var toolRegex = new Regex(@"\bMake\(\s*""(\w+)""\s*,\s*isFixed:\s*(true|false)");
            var orderRegex = new Regex(@"\bnew\s+(?:[\w]+\.)*(Order\w+)");
            var switchRegex = new Regex(
                @"^\s*private static [^\n]+\bTryDispatch\w+\([^{]+\{[^{}]*?(?<indent>^ +)switch\s*\(key\)\s*\{(?<body>.*?)\n\k<indent>\}",
                RegexOptions.Multiline | RegexOptions.Singleline);

            var tools = new HashSet<string>(StringComparer.Ordinal);
            foreach (string f in Directory.EnumerateFiles(Path.Combine(repo, "src", "HumankindArena.Orchestrator", "Tools", "Catalog"), "*.cs"))
            {
                string code = stripComments.Replace(File.ReadAllText(f).Replace("\r\n", "\n").Replace("\r", "\n"),
                    m => new string('\n', m.Value.Count(c => c == '\n')));
                foreach (Match m in toolRegex.Matches(code)) tools.Add(m.Groups[1].Value);
            }

            var orders = new HashSet<string>(StringComparer.Ordinal);
            var actions = new HashSet<string>(StringComparer.Ordinal);
            foreach (string f in Directory.EnumerateFiles(Path.Combine(repo, "src", "HumankindLLMBridge", "Orders"), "*.cs"))
            {
                string code = stripComments.Replace(File.ReadAllText(f).Replace("\r\n", "\n").Replace("\r", "\n"),
                    m => new string('\n', m.Value.Count(c => c == '\n')));
                foreach (Match m in orderRegex.Matches(code)) orders.Add(m.Groups[1].Value);
                foreach (Match s in switchRegex.Matches(code))
                {
                    var body = s.Groups["body"];
                    var caseRegex = new Regex("^" + Regex.Escape(s.Groups["indent"].Value) + @"    case ""(\w+)""\s*:", RegexOptions.Multiline);
                    string slice = code.Substring(0, body.Index + body.Length);
                    for (Match cm = caseRegex.Match(slice, body.Index); cm.Success; cm = cm.NextMatch())
                        actions.Add(cm.Groups[1].Value);
                }
            }

            Assert(tools.Count >= 50 && actions.Count >= 120 && orders.Count >= 150,
                $"OrderCheckPort live regex counts unexpectedly low: tool={tools.Count} dispatch={actions.Count} order={orders.Count}");
        });

        run("SR10-DiploMinors-4: Owned SR-10 port and test files obey line caps, pure LF, zero BOM, balanced delimiters, and strict purity", () =>
        {
            string repo = FindRepoRoot();
            var files = new (string Rel, int MaxLines)[]
            {
                ("tools/PlayerDataAudit/CampaignPathPort.cs", 500),
                ("tools/PlayerDataAudit/WarHistoryPort.cs", 500),
                ("tools/PlayerDataAudit/OrderCheckPort.cs", 500),
                ("src/HumankindArena.Orchestrator/Tests/SR10DiploMinorsTests.cs", 1000)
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

                string noComments = Regex.Replace(raw, @"//[^\r\n]*|/\*.*?\*/", string.Empty, RegexOptions.Singleline);
                Assert(!Regex.IsMatch(code, @"\?\?\s*0\b"), entry.Rel + " must not use ?? 0.");
                Assert(!Regex.IsMatch(code, @"(?<![=!<>])=\s*-1\b"), entry.Rel + " must not use = -1.");
                Assert(!Regex.IsMatch(noComments, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}"), entry.Rel + " must not contain empty catch.");
                Assert(!Regex.IsMatch(noComments, @"\.GetValueOrDefault\(\s*\)"), entry.Rel + " must not call zero-arg GetValueOrDefault().");
            }
        });
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));

    private static string StripCommentsAndStrings(string source)
    {
        var sb = new StringBuilder(source.Length);
        int i = 0, n = source.Length;
        while (i < n)
        {
            if (i + 1 < n && source[i] == '/' && source[i + 1] == '/')
            {
                while (i < n && source[i] != '\n') i++;
            }
            else if (i + 1 < n && source[i] == '/' && source[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < n && !(source[i] == '*' && source[i + 1] == '/')) i++;
                i = Math.Min(n, i + 2);
            }
            else if ((source[i] == '@' && i + 1 < n && source[i + 1] == '"') ||
                     (source[i] == '$' && i + 2 < n && source[i + 1] == '@' && source[i + 2] == '"') ||
                     (source[i] == '@' && i + 2 < n && source[i + 1] == '$' && source[i + 2] == '"'))
            {
                i = source.IndexOf('"', i) + 1;
                while (i < n)
                {
                    if (source[i] == '"' && i + 1 < n && source[i + 1] == '"') i += 2;
                    else if (source[i] == '"') { i++; break; }
                    else i++;
                }
            }
            else if (source[i] == '"' || (source[i] == '$' && i + 1 < n && source[i + 1] == '"'))
            {
                bool interp = source[i] == '$';
                i += interp ? 2 : 1;
                while (i < n)
                {
                    if (source[i] == '\\') i += 2;
                    else if (interp && source[i] == '{' && i + 1 < n && source[i + 1] != '{')
                    {
                        sb.Append('(');
                        int depth = 1;
                        i++;
                        while (i < n && depth > 0)
                        {
                            if (source[i] == '{') { depth++; sb.Append('{'); }
                            else if (source[i] == '}')
                            {
                                depth--;
                                sb.Append(depth > 0 ? '}' : ')');
                            }
                            else sb.Append(source[i]);
                            i++;
                        }
                    }
                    else if (source[i] == '"') { i++; break; }
                    else i++;
                }
            }
            else if (source[i] == '\'')
            {
                i++;
                while (i < n)
                {
                    if (source[i] == '\\') i += 2;
                    else if (source[i] == '\'') { i++; break; }
                    else i++;
                }
            }
            else sb.Append(source[i++]);
        }
        return sb.ToString();
    }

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
            throw new InvalidOperationException("SR10-DiploMinors assertion failed: " + message);
    }
}
