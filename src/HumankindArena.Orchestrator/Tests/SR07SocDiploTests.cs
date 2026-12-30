using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-07 Society &amp; Diplomacy verification suite (R23 native int.MaxValue permanent status sentinel):
/// - SR07-SocDiplo-1: PermanentStatusDurationSentinel equals int.MaxValue (2147483647), cites SR08 IL,
///   and removes 1_000_000_000 from LateTelemetryInlineSummaries.cs and LateWarTelemetryPanels.cs.
/// - SR07-SocDiplo-2: FormatActiveStatusDuration and HasNativeStatusDuration treat 1_000_000_000 and
///   2_147_483_646 as finite durations, int.MaxValue as permanent, negatives as unknown, and 0 as 0t.
/// - SR07-SocDiplo-3: BuildActiveStatusGroupKey and LateWarTelemetryPanels.AppendEntityStatuses keep
///   1_000_000_000 / 2_147_483_646 distinct from int.MaxValue (perm / permanent).
/// - SR07-SocDiplo-4: Line caps, pure LF, zero BOM, balanced delimiters, and strict-gate purity.
/// </summary>
public static class SR07SocDiploTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR07-SocDiplo-1 (R23): PermanentStatusDurationSentinel matches native int.MaxValue with SR08 IL proof", () =>
        {
            string root = FindRepoRoot();
            string inlineSrc = ReadRepo(root, "src/HumankindArena.CliHost/Panels/LateTelemetryInlineSummaries.cs");
            string warSrc = ReadRepo(root, "src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.cs");

            Assert(inlineSrc.Contains("internal const int PermanentStatusDurationSentinel = int.MaxValue;", StringComparison.Ordinal) &&
                   !inlineSrc.Contains("1_000_000_000", StringComparison.Ordinal) &&
                   !warSrc.Contains("1_000_000_000", StringComparison.Ordinal) &&
                   inlineSrc.Contains("SR08_ransack_nuclear_trade_cutforest.il.txt:5190-5237", StringComparison.Ordinal) &&
                   inlineSrc.Contains("StatusInfo::get_HasDuration()", StringComparison.Ordinal),
                "LateTelemetryInlineSummaries.cs must define int.MaxValue sentinel, cite SR08 IL, and contain zero 1_000_000_000 literals.");

            FieldInfo? field = typeof(LateTelemetryInlineSummaries).GetField(
                "PermanentStatusDurationSentinel",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert(field != null && field.IsLiteral && field.IsAssembly &&
                   field.GetRawConstantValue() is int val && val == int.MaxValue,
                "PermanentStatusDurationSentinel must be internal const int == int.MaxValue (2147483647).");
        });

        run("SR07-SocDiplo-2 (R23): 1_000_000_000 and 2_147_483_646 format as finite while int.MaxValue formats as permanent", () =>
        {
            Assert(LateTelemetryInlineSummaries.HasNativeStatusDuration(new ActiveStatusDto { RemainingTurns = 1_000_000_000, InitialDuration = 1_000_000_000 }) &&
                   LateTelemetryInlineSummaries.HasNativeStatusDuration(new ActiveStatusDto { RemainingTurns = 2_147_483_646, InitialDuration = 2_147_483_646 }) &&
                   LateTelemetryInlineSummaries.HasNativeStatusDuration(new ActiveStatusDto { RemainingTurns = 0, InitialDuration = 0 }) &&
                   !LateTelemetryInlineSummaries.HasNativeStatusDuration(new ActiveStatusDto { RemainingTurns = int.MaxValue, InitialDuration = int.MaxValue }) &&
                   !LateTelemetryInlineSummaries.HasNativeStatusDuration(new ActiveStatusDto { RemainingTurns = -1, InitialDuration = 5 }) &&
                   !LateTelemetryInlineSummaries.HasNativeStatusDuration(null),
                "HasNativeStatusDuration must mirror native StatusInfo::get_HasDuration() (Duration != 2147483647 && Duration >= 0).");

            Assert(LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 1_000_000_000, InitialDuration = 1_000_000_000 }) == "1000000000/1000000000t" &&
                   LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 1_000_000_000, InitialDuration = 0 }) == "1000000000t" &&
                   LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 2_147_483_646, InitialDuration = 2_147_483_646 }) == "2147483646/2147483646t" &&
                   LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 2_147_483_646, InitialDuration = 0 }) == "2147483646t" &&
                   LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = int.MaxValue, InitialDuration = int.MaxValue }) == "permanent" &&
                   LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = int.MaxValue, InitialDuration = 0 }) == "permanent" &&
                   LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 5, InitialDuration = int.MaxValue }) == "5t (permanent initial)" &&
                   LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = -5, InitialDuration = 5 }) == "unknown" &&
                   LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 0, InitialDuration = 0 }) == "0t" &&
                   LateTelemetryInlineSummaries.FormatActiveStatusDuration(null) == "unknown",
                "FormatActiveStatusDuration must map only int.MaxValue to permanent and keep 1_000_000_000 and 2_147_483_646 finite.");
        });

        run("SR07-SocDiplo-3 (R23): Grouping and panel rendering separate large finite durations from native permanent", () =>
        {
            var finiteLarge = new ActiveStatusDto { DefinitionName = "Status_X", LocalizedName = "Status X", RemainingTurns = 2_147_483_646, InitialDuration = 2_147_483_646, TurnWhenApplied = 10, State = "Running" };
            var billion = new ActiveStatusDto { DefinitionName = "Status_X", LocalizedName = "Status X", RemainingTurns = 1_000_000_000, InitialDuration = 1_000_000_000, TurnWhenApplied = 10, State = "Running" };
            var perm = new ActiveStatusDto { DefinitionName = "Status_X", LocalizedName = "Status X", RemainingTurns = int.MaxValue, InitialDuration = int.MaxValue, TurnWhenApplied = 10, State = "Running" };
            var neg = new ActiveStatusDto { DefinitionName = "Status_X", LocalizedName = "Status X", RemainingTurns = -2, InitialDuration = 5, TurnWhenApplied = 10, State = "Running" };

            string kLarge = LateTelemetryInlineSummaries.BuildActiveStatusGroupKey("Army", new[] { finiteLarge });
            string kBillion = LateTelemetryInlineSummaries.BuildActiveStatusGroupKey("Army", new[] { billion });
            string kPerm = LateTelemetryInlineSummaries.BuildActiveStatusGroupKey("Army", new[] { perm });
            string kNeg = LateTelemetryInlineSummaries.BuildActiveStatusGroupKey("Army", new[] { neg });
            Assert(kLarge.Contains("|2147483646|2147483646|", StringComparison.Ordinal) &&
                   kBillion.Contains("|1000000000|1000000000|", StringComparison.Ordinal) &&
                   kPerm.Contains("|perm|", StringComparison.Ordinal) &&
                   kNeg.Contains("|unk|5|", StringComparison.Ordinal) &&
                   kLarge != kPerm && kBillion != kPerm,
                "BuildActiveStatusGroupKey must separate finite large durations from native permanent.");

            var sb = new StringBuilder();
            var data = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0,
                OwnArmyStatuses = new List<EntityActiveStatusesDto>
                {
                    new EntityActiveStatusesDto
                    {
                        EntityGuid = 7001UL,
                        EntityKind = "Army",
                        Statuses = new List<ActiveStatusDto> { billion, finiteLarge, perm, neg }
                    }
                }
            };
            LateWarTelemetryPanels.AppendEntityStatuses(sb, data, 7001UL);
            string rendered = sb.ToString();
            Assert(rendered.Contains("1000000000/1000000000t", StringComparison.Ordinal) &&
                   rendered.Contains("2147483646/2147483646t", StringComparison.Ordinal) &&
                   rendered.Contains("(permanent,", StringComparison.Ordinal) &&
                   rendered.Contains("(unknown,", StringComparison.Ordinal),
                $"AppendEntityStatuses must render 1_000_000_000/2_147_483_646 finite, int.MaxValue permanent, and negative unknown:\n{rendered}");
        });

        run("SR07-SocDiplo-4: Owned SR-07 files obey line caps, pure LF, zero BOM, balanced delimiters, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var files = new (string Rel, int Cap, bool CheckStrict)[]
            {
                ("src/HumankindArena.CliHost/Panels/LateTelemetryInlineSummaries.cs", 970, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound16DDeadFieldAndMagicTableHygieneTests.cs", 980, false),
                ("src/HumankindArena.Orchestrator/Tests/SR01SocDiploTests.cs", 970, false),
                ("src/HumankindArena.Orchestrator/Tests/SR02SocDiploTests.cs", 970, false),
                ("src/HumankindArena.Orchestrator/Tests/SR07SocDiploTests.cs", 980, false)
            };

            foreach (var (rel, cap, checkStrict) in files)
            {
                string path = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(path);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                Assert(!raw.Contains('\r'), $"{rel} must use pure LF line endings.");
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines} lines (cap <= {cap}).");

                string codeOnly = StripCommentsAndStrings(raw);
                string noComments = StripComments(raw);
                int braces = 0, parens = 0, brackets = 0;
                foreach (char c in codeOnly)
                {
                    if (c == '{') braces++;
                    else if (c == '}') braces--;
                    else if (c == '(') parens++;
                    else if (c == ')') parens--;
                    else if (c == '[') brackets++;
                    else if (c == ']') brackets--;
                    Assert(braces >= 0 && parens >= 0 && brackets >= 0, $"{rel} has unmatched closing delimiter.");
                }
                Assert(braces == 0 && parens == 0 && brackets == 0, $"{rel} has unbalanced delimiters.");

                if (checkStrict)
                {
                    Assert(!Regex.IsMatch(codeOnly, @"\?\?\s*0\b"), $"{rel} contains '?? 0'.");
                    Assert(!Regex.IsMatch(codeOnly, @"=\s*-1\b"), $"{rel} contains '= -1'.");
                    Assert(!Regex.IsMatch(codeOnly, @"\?\?\s*int\.MaxValue\b"), $"{rel} contains '?? int.MaxValue'.");
                    Assert(!Regex.IsMatch(noComments, @"\.GetValueOrDefault\(\s*\)"), $"{rel} contains zero-arg '.GetValueOrDefault()'.");
                    Assert(!Regex.IsMatch(codeOnly, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}"), $"{rel} contains silent catch.");
                }
            }
        });
    }

    private static string StripComments(string src)
    {
        var sb = new StringBuilder(src.Length);
        bool inStr = false, inVerbatim = false, inChar = false, inLine = false, inBlock = false;
        for (int i = 0; i < src.Length; i++)
        {
            char c = src[i];
            char n = i + 1 < src.Length ? src[i + 1] : '\0';
            if (inLine) { if (c == '\n') { inLine = false; sb.Append(c); } continue; }
            if (inBlock) { if (c == '*' && n == '/') { inBlock = false; i++; } continue; }
            if (inVerbatim) { sb.Append(c); if (c == '"' && n == '"') { sb.Append(n); i++; } else if (c == '"') inVerbatim = false; continue; }
            if (inStr) { sb.Append(c); if (c == '\\' && n != '\0') { sb.Append(n); i++; } else if (c == '"') inStr = false; continue; }
            if (inChar) { sb.Append(c); if (c == '\\' && n != '\0') { sb.Append(n); i++; } else if (c == '\'') inChar = false; continue; }
            if (c == '/' && n == '/') { inLine = true; i++; continue; }
            if (c == '/' && n == '*') { inBlock = true; i++; continue; }
            if (c == '@' && n == '"') { inVerbatim = true; sb.Append(c).Append(n); i++; continue; }
            if (c == '"') { inStr = true; sb.Append(c); continue; }
            if (c == '\'') { inChar = true; sb.Append(c); continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static string StripCommentsAndStrings(string src)
    {
        var sb = new StringBuilder(src.Length);
        bool inStr = false, inVerbatim = false, inChar = false, inLine = false, inBlock = false;
        for (int i = 0; i < src.Length; i++)
        {
            char c = src[i];
            char n = i + 1 < src.Length ? src[i + 1] : '\0';
            if (inLine) { if (c == '\n') { inLine = false; sb.Append(c); } continue; }
            if (inBlock) { if (c == '*' && n == '/') { inBlock = false; i++; } continue; }
            if (inVerbatim) { if (c == '"' && n == '"') i++; else if (c == '"') inVerbatim = false; continue; }
            if (inStr) { if (c == '\\' && n != '\0') i++; else if (c == '"') inStr = false; continue; }
            if (inChar) { if (c == '\\' && n != '\0') i++; else if (c == '\'') inChar = false; continue; }
            if (c == '/' && n == '/') { inLine = true; i++; continue; }
            if (c == '/' && n == '*') { inBlock = true; i++; continue; }
            if (c == '@' && n == '"') { inVerbatim = true; i++; continue; }
            if (c == '"') { inStr = true; continue; }
            if (c == '\'') { inChar = true; continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));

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
        if (!condition) throw new InvalidOperationException("SR07-SocDiplo assertion failed: " + message);
    }
}
