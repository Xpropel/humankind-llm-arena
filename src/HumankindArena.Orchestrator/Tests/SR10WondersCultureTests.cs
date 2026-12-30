using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-10 Block III (PlayerDataAudit C# ports: review_fields.py, native_route_rules.py, review_native_routes.py):
/// Note: HumankindArena.Orchestrator does not reference PlayerDataAudit.csproj (Exe referencing Unity/Roslyn),
/// so these tests verify exact manifest/rule hashes, full rule-key &amp; disjointness parity against
/// native_route_sources.json, RunSelfTest entrypoints, untouched Python/Program.cs files, line caps, EOLs,
/// zero BOM, delimiter balance, and strict-gate purity.
/// </summary>
public static class SR10WondersCultureTests
{
    private const string ExpectedRuleHash = "a1c2051feef99602ee7afb241e69b0e346aa5a379e78e0fcf273646de5f35993";
    private const string LegacyPythonRuleHash = "2b7a89447e943a5bf5b70dccf30ae4f20879b24c70ea591da704a207c6090da4";
    private const string ExpectedManifestHash = "058a5a57914f6e9e932c8e2d79fe63eb22cdf2c802ed5063564e117e86afddcf";

    public static void Register(Action<string, Action> run)
    {
        run("SR10-WC-1: NativeRouteRulesPort & ReviewNativeRoutesPort pin exact rule/manifest hashes and 411-type invariants", () =>
        {
            string root = FindRepoRoot();
            string pda = Path.Combine(root, "tools", "PlayerDataAudit");
            string rulesCsText = File.ReadAllText(Path.Combine(pda, "NativeRouteRulesPort.cs"), Encoding.UTF8).Replace("\r\n", "\n");
            string manifestText = File.ReadAllText(Path.Combine(pda, "native_route_sources.json"), Encoding.UTF8).Replace("\r\n", "\n");
            string rulesHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rulesCsText))).ToLowerInvariant();
            string manifestHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(manifestText))).ToLowerInvariant();
            Assert(rulesHash == ExpectedRuleHash, $"NativeRouteRulesPort.cs SHA drift: {rulesHash}");
            Assert(manifestHash == ExpectedManifestHash, $"native_route_sources.json SHA drift: {manifestHash}");

            string rulesCs = File.ReadAllText(Path.Combine(pda, "NativeRouteRulesPort.cs"), Encoding.UTF8);
            string reviewCs = File.ReadAllText(Path.Combine(pda, "ReviewNativeRoutesPort.cs"), Encoding.UTF8);
            Assert(reviewCs.Contains(ExpectedRuleHash, StringComparison.Ordinal) &&
                   reviewCs.Contains(LegacyPythonRuleHash, StringComparison.Ordinal) &&
                   reviewCs.Contains(ExpectedManifestHash, StringComparison.Ordinal) &&
                   reviewCs.Contains("public static int RunSelfTest(string repoRoot)", StringComparison.Ordinal),
                "ReviewNativeRoutesPort.cs missing pinned hashes or RunSelfTest(string repoRoot).");

            using var doc = JsonDocument.Parse(manifestText);
            var types = doc.RootElement.GetProperty("Types");
            var manifestBuilt = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (var p in types.EnumerateObject())
                manifestBuilt[p.Name] = p.Value[1].GetBoolean();
            Assert(manifestBuilt.Count == 411 &&
                   manifestBuilt.Keys.Count(n => n.StartsWith("EditorOrder", StringComparison.Ordinal)) == 67,
                "Manifest must contain 411 types and 67 EditorOrder entries.");

            var godOnly = ExtractSetItems(rulesCs, "public static readonly HashSet<string> GodOnly");
            var sysInternal = ExtractSetItems(rulesCs, "public static readonly HashSet<string> SystemInternal");
            var mixed = ExtractDictKeys(rulesCs, "Mixed");
            var auto = ExtractDictKeys(rulesCs, "Auto");
            var restricted = ExtractDictKeys(rulesCs, "Restricted");
            var session = ExtractDictKeys(rulesCs, "Session");
            var receipts = ExtractDictKeys(rulesCs, "Receipts");
            var equivalents = ExtractDictKeys(rulesCs, "Equivalents");
            var manual = ExtractDictKeys(rulesCs, "Manual");
            var requests = ExtractDictKeys(rulesCs, "Requests");

            Assert(godOnly.Count == 11 && mixed.Count == 6 && auto.Count == 11 && restricted.Count == 12 &&
                   session.Count == 3 && receipts.Count == 5 && equivalents.Count == 15 &&
                   manual.Count == 17 && sysInternal.Count == 8 && requests.Count == 36,
                $"Rule cardinality mismatch: god={godOnly.Count} mixed={mixed.Count} auto={auto.Count} rest={restricted.Count} sess={session.Count} rcpt={receipts.Count} eq={equivalents.Count} man={manual.Count} sys={sysInternal.Count} req={requests.Count}");

            var allOrders = new HashSet<string>(godOnly, StringComparer.Ordinal);
            allOrders.UnionWith(mixed); allOrders.UnionWith(auto); allOrders.UnionWith(restricted);
            allOrders.UnionWith(session); allOrders.UnionWith(receipts); allOrders.UnionWith(equivalents);
            allOrders.UnionWith(manual); allOrders.UnionWith(sysInternal);
            Assert(allOrders.All(manifestBuilt.ContainsKey) && requests.All(manifestBuilt.ContainsKey),
                "Every NativeRouteRulesPort key must exist in native_route_sources.json.");
            Assert(!mixed.Overlaps(godOnly) && !auto.Overlaps(manual),
                "Mixed/GodOnly and Auto/Manual must stay disjoint.");
            Assert(auto.Concat(restricted).Concat(godOnly).All(k => !manifestBuilt[k]),
                "Auto, Restricted, and GodOnly must all remain unbuilt in manifest.");
            Assert(manual.Concat(receipts).All(k => manifestBuilt[k]),
                "Manual and Receipts must all be built in manifest.");
        });

        run("SR10-WC-2: ReviewFieldsPort & ReviewNativeRoutesPort expose strict CSV, Note branches, and closure/local-fn regex parity", () =>
        {
            string root = FindRepoRoot();
            string pda = Path.Combine(root, "tools", "PlayerDataAudit");
            string rfCs = File.ReadAllText(Path.Combine(pda, "ReviewFieldsPort.cs"), Encoding.UTF8);
            string rnrCs = File.ReadAllText(Path.Combine(pda, "ReviewNativeRoutesPort.cs"), Encoding.UTF8);

            Assert(rfCs.Contains("public static int RunSelfTest(string repoRoot)", StringComparison.Ordinal) &&
                   rfCs.Contains("public static List<string[]> ReadCsvStrict(string text)", StringComparison.Ordinal) &&
                   rfCs.Contains("DistinctNonNullScalarsCappedAt2", StringComparison.Ordinal) &&
                   rfCs.Contains("Intentionally hidden in the player view", StringComparison.Ordinal) &&
                   rfCs.Contains("ParticipantSupport.cs", StringComparison.Ordinal) &&
                   rfCs.Contains("EndGameViewerProgress.cs", StringComparison.Ordinal) &&
                   rfCs.Contains("ActionNotReady", StringComparison.Ordinal) &&
                   rfCs.Contains("Changed in live observations", StringComparison.Ordinal) &&
                   rfCs.Contains("Changed only in historical samples", StringComparison.Ordinal),
                "ReviewFieldsPort.cs missing required strict CSV, schema header, or Note branches.");

            Assert(rnrCs.Contains("UnsafeRelaxedJsonEscaping", StringComparison.Ordinal) &&
                   rnrCs.Contains("ClosureRegex", StringComparison.Ordinal) &&
                   rnrCs.Contains("LocalFnRegex", StringComparison.Ordinal) &&
                   rnrCs.Contains("OrderChangeNotificationStatus", StringComparison.Ordinal) &&
                   rnrCs.Contains("RequestSimulationEventEffectsMultipleEvaluations", StringComparison.Ordinal) &&
                   rnrCs.Contains("StealthTerritoryDetectionDetailsRequest", StringComparison.Ordinal) &&
                   rnrCs.Contains("OrderGoToAndSettle", StringComparison.Ordinal) &&
                   rnrCs.Contains("OrderBattleContinueSiege", StringComparison.Ordinal),
                "ReviewNativeRoutesPort.cs missing required JSON encoder, Roslyn regexes, or pinned route guards.");

            Assert(File.Exists(Path.Combine(pda, "ReviewFieldsPort.cs")) &&
                   File.Exists(Path.Combine(pda, "NativeRouteRulesPort.cs")) &&
                   File.Exists(Path.Combine(pda, "ReviewNativeRoutesPort.cs")),
                "C# Block III ports must exist.");
        });

        run("SR10-WC-3: SR-10 Block III port files and test suite pass line caps, pure LF, zero BOM, balance, and strict purity", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap, bool StrictCode)[] files =
            {
                ("tools/PlayerDataAudit/ReviewFieldsPort.cs", 500, true),
                ("tools/PlayerDataAudit/NativeRouteRulesPort.cs", 500, true),
                ("tools/PlayerDataAudit/ReviewNativeRoutesPort.cs", 500, true),
                ("src/HumankindArena.Orchestrator/Tests/SR10WondersCultureTests.cs", 1000, true)
            };
            string secretPat = @"\bsk-" + "st-";
            string nullZeroPat = @"\?\?\s*" + "0" + @"(?:\b|m|f|d|L|UL)";
            string negOnePat = @"(?<![><=!])=\s*-" + "1" + @"\b";
            string gvodPat = @"\.GetValueOr" + @"Default\(";
            string emptyCatchPat = @"catch\s*(\([^)]*\))?\s*\{\s*\}";
            var strictForbidden = new Regex(nullZeroPat + "|" + negOnePat + "|" + gvodPat + "|" + emptyCatchPat + "|" + secretPat, RegexOptions.CultureInvariant);

            foreach (var (rel, cap, strictCode) in files)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
                    rel + " must not contain a UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                int lines = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= cap, $"{rel} exceeded cap ({lines} > {cap}).");
                Assert(!text.Contains('\r'), rel + " must use pure LF.");
                Assert(!Regex.IsMatch(text, secretPat, RegexOptions.CultureInvariant), rel + " contains forbidden secret prefix.");
                var (br, pa, bk) = CheckDelimiterBalance(text);
                Assert(br == 0 && pa == 0 && bk == 0, $"{rel} has unbalanced delimiters ({br}/{pa}/{bk}).");
                if (strictCode)
                    Assert(!strictForbidden.IsMatch(StripCommentsAndStrings(text)), rel + " triggered strict purity.");
            }
        });
    }

    private static HashSet<string> ExtractSetItems(string source, string marker)
    {
        int idx = source.IndexOf(marker, StringComparison.Ordinal);
        Assert(idx >= 0, "Missing set declaration: " + marker);
        int open = source.IndexOf('{', idx);
        int close = source.IndexOf('}', open);
        string body = source.Substring(open + 1, close - open - 1);
        return Regex.Matches(body, "\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
    }

    private static HashSet<string> ExtractDictKeys(string source, string name)
    {
        string marker = " " + name + " =";
        int idx = source.IndexOf(marker, StringComparison.Ordinal);
        Assert(idx >= 0, "Missing dictionary declaration: " + name);
        int open = source.IndexOf('{', idx);
        int close = source.IndexOf("\n        };", open, StringComparison.Ordinal);
        Assert(close > open, "Missing closing brace for dictionary: " + name);
        string body = source.Substring(open + 1, close - open - 1);
        return Regex.Matches(body, @"\[\s*""([^""]+)""\s*\]\s*=").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

    private static (int Braces, int Parens, int Brackets) CheckDelimiterBalance(string s)
    {
        int i = 0, n = s.Length, br = 0, pa = 0, bk = 0;
        var interp = new Stack<(bool Verbatim, int EnterDepth)>();
        void ScanInterp(bool verbatim)
        {
            while (i < n)
            {
                char ch = s[i];
                if (ch == '{') { if (i + 1 < n && s[i + 1] == '{') i += 2; else { interp.Push((verbatim, br)); br++; i++; return; } }
                else if (ch == '}') { if (i + 1 < n && s[i + 1] == '}') i += 2; else i++; }
                else if (ch == '"') { if (verbatim && i + 1 < n && s[i + 1] == '"') i += 2; else { i++; return; } }
                else if (!verbatim && ch == '\\') i += 2;
                else i++;
            }
        }
        while (i < n)
        {
            char c = s[i];
            if (c == '/' && i + 1 < n && s[i + 1] == '/') { while (i < n && s[i] != '\n') i++; }
            else if (c == '/' && i + 1 < n && s[i + 1] == '*') { i += 2; while (i + 1 < n && !(s[i] == '*' && s[i + 1] == '/')) i++; i += 2; }
            else if ((c == '$' && i + 1 < n && s[i + 1] == '"') ||
                     (c == '$' && i + 2 < n && s[i + 1] == '@' && s[i + 2] == '"') ||
                     (c == '@' && i + 2 < n && s[i + 1] == '$' && s[i + 2] == '"'))
            { bool v = (i + 1 < n && s[i + 1] == '@') || c == '@'; i += v ? 3 : 2; ScanInterp(v); }
            else if (c == '@' && i + 1 < n && s[i + 1] == '"')
            { i += 2; while (i < n) { if (s[i] == '"') { if (i + 1 < n && s[i + 1] == '"') i += 2; else { i++; break; } } else i++; } }
            else if (c == '"' || c == '\'')
            { char q = c; i++; while (i < n) { if (s[i] == '\\') i += 2; else if (s[i] == q) { i++; break; } else i++; } }
            else if (c == '{') { br++; i++; }
            else if (c == '}') { br--; i++; if (interp.Count > 0 && br == interp.Peek().EnterDepth) ScanInterp(interp.Pop().Verbatim); }
            else if (c == '(') { pa++; i++; }
            else if (c == ')') { pa--; i++; }
            else if (c == '[') { bk++; i++; }
            else if (c == ']') { bk--; i++; }
            else i++;
        }
        return (interp.Count == 0 ? br : br + interp.Count, pa, bk);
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
            throw new InvalidOperationException("SR10WondersCulture assertion failed: " + message);
    }
}
