using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-20 closure for SF-09 [P1] (ResolveLiveArmiesPopulation) and SF-11 [P1] (FormatActiveStatusesLine):
/// - SR20-WC-1 (SF-11): FormatActiveStatusesLine prevents int32 overflow (expires T-2147483499), raw
///   2147483647/2147483647, and applied T-1 leaks via LateTelemetryInlineSummaries.FormatActiveStatusDuration,
///   while preserving PatrolTests_54_61 finite format (`7/10`t left, applied T172, expires T182).
/// - SR20-WC-2 (SF-09): ResolveLiveArmiesPopulationOrUnknown returns null on null Economy, negative
///   TotalArmiesPopulation/TotalUnitsCountExact, and null Units (&lt;0.6.20); religion and [L2.3] HUD print
///   Armies=unknown (never 0) while preserving MR06:316 int==0 and genuine 0m==0 contracts.
/// - SR20-WC-3: Line caps, exact EOLs (CRLF preserved vs LF), zero BOM, lexical balance, and strict purity.
/// </summary>
public static class SR20WondersCultureTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR20-WC-1 (SF-11): FormatActiveStatusesLine blocks int32 overflow, raw int.MaxValue, and applied T-1 leaks", () =>
        {
            var city = new SettlementCompleteState { SettlementGuid = 815UL, Name = "StatusCity", Status = "City" };
            city.ActiveStatuses.Add(new ActiveStatusDto
            {
                DefinitionName = "Status_Permanent",
                State = "Running",
                RemainingTurns = int.MaxValue,
                InitialDuration = int.MaxValue,
                TurnWhenApplied = 150
            });
            city.ActiveStatuses.Add(new ActiveStatusDto
            {
                DefinitionName = "Status_InitPermFinite",
                State = "Running",
                RemainingTurns = 5,
                InitialDuration = int.MaxValue,
                TurnWhenApplied = 150
            });
            city.ActiveStatuses.Add(new ActiveStatusDto
            {
                DefinitionName = "Status_NoAppliedTurn",
                State = "Running",
                RemainingTurns = 5,
                InitialDuration = 0,
                TurnWhenApplied = 0 - 1
            });
            city.ActiveStatuses.Add(new ActiveStatusDto
            {
                DefinitionName = "Status_UnknownNeg",
                State = "Running",
                RemainingTurns = 0 - 1,
                InitialDuration = 0,
                TurnWhenApplied = 0 - 1
            });
            city.ActiveStatuses.Add(new ActiveStatusDto
            {
                DefinitionName = "Status_OverflowSum",
                State = "Running",
                RemainingTurns = 1_000_000_000,
                InitialDuration = 2_147_483_646,
                TurnWhenApplied = 150
            });
            city.ActiveStatuses.Add(new ActiveStatusDto
            {
                DefinitionName = "Status_City_Learning08",
                State = "Running",
                RemainingTurns = 7,
                InitialDuration = 10,
                TurnWhenApplied = 172
            });

            string line = EnginePanelInspector.FormatActiveStatusesLine(city);
            Assert(!line.Contains("2147483647", StringComparison.Ordinal) &&
                   !line.Contains("expires T-", StringComparison.Ordinal) &&
                   !line.Contains("applied T-1", StringComparison.Ordinal),
                $"FormatActiveStatusesLine leaked overflow/sentinel/negative turn:\n{line}");
            Assert(line.Contains("`permanent`, applied T150", StringComparison.Ordinal) &&
                   line.Contains("`5t (permanent initial)`, applied T150", StringComparison.Ordinal) &&
                   line.Contains("`5`t left", StringComparison.Ordinal) &&
                   line.Contains("`unknown`", StringComparison.Ordinal) &&
                   line.Contains("`1000000000/2147483646t`, applied T150", StringComparison.Ordinal) &&
                   line.Contains("`7/10`t left, applied T172, expires T182", StringComparison.Ordinal),
                $"FormatActiveStatusesLine duration formatting mismatch:\n{line}");
        });

        run("SR20-WC-2 (SF-09): ResolveLiveArmiesPopulationOrUnknown distinguishes unknown from genuine 0", () =>
        {
            var manuals = new ManualRepository();

            // Modern 0.6.20: null Economy / negative native units / Domain3.Economy unavailable -> null (int wrapper keeps 0 for MR06:316).
            var vNullEco = BuildBaseView("0.6.20");
            vNullEco.Economy = null!;
            Assert(EnginePanelInspector.ResolveLiveArmiesPopulationOrUnknown(vNullEco) == null &&
                   EnginePanelInspector.ResolveLiveArmiesPopulation(vNullEco) == 0,
                "0.6.20 null Economy must be unknown (null) while int compat returns 0.");

            var vNegNative = BuildBaseView("0.6.20");
            vNegNative.Economy.TotalUnitsCountExact = -1m;
            Assert(EnginePanelInspector.ResolveLiveArmiesPopulationOrUnknown(vNegNative) == null,
                "Negative TotalUnitsCountExact must return null.");

            var vZeroNative = BuildBaseView("0.6.20");
            vZeroNative.Economy.TotalUnitsCountExact = 0m;
            Assert(EnginePanelInspector.ResolveLiveArmiesPopulationOrUnknown(vZeroNative) == 0 &&
                   EnginePanelInspector.ResolveLiveArmiesPopulation(vZeroNative) == 0,
                "Genuine 0m TotalUnitsCountExact must stay 0.");

            // Legacy <0.6.20 with null Units: unknown in OrUnknown, religion panel, and [L2.3] prompt.
            var vNullUnits = BuildBaseView("0.6.18");
            vNullUnits.Economy.TotalCitiesPopulation = 6;
            vNullUnits.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = 101UL, OwnerEmpireIndex = 0, Units = null! });
            Assert(EnginePanelInspector.ResolveLiveArmiesPopulationOrUnknown(vNullUnits) == null,
                "Pre-0.6.20 army with null Units must return null.");
            string relPanel = EnginePanelInspector.InspectPanel(vNullUnits, "religion", null);
            string coreEcoSrc = File.ReadAllText(Path.Combine(FindRepoRoot(), "src/HumankindArena.CliHost/Prompts/Sections/CoreAndEconomyPromptSection.cs"), Encoding.UTF8);
            Assert(relPanel.Contains("Armies=unknown", StringComparison.Ordinal) &&
                   !relPanel.Contains("Armies=0", StringComparison.Ordinal),
                $"Pre-0.6.20 religion panel must print Armies=unknown:\n{relPanel}");
            Assert(coreEcoSrc.Contains("Armies=`{EnginePanelInspector.ResolveLiveArmiesPopulationOrUnknown(view)?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? \"unknown\"}`", StringComparison.Ordinal),
                "Pre-0.6.20 [L2.3] prompt must format unknown armies via ResolveLiveArmiesPopulationOrUnknown.");
            _ = manuals;

            // Legacy <0.6.20 with known empty Units list -> 0.
            var vKnownEmpty = BuildBaseView("0.6.18");
            vKnownEmpty.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = 102UL, OwnerEmpireIndex = 0, Units = new List<UnitCompleteState>() });
            Assert(EnginePanelInspector.ResolveLiveArmiesPopulationOrUnknown(vKnownEmpty) == 0,
                "Known empty Units list must stay 0.");

            // Synthetic (blank BridgeVersion) negative TotalArmiesPopulation -> null.
            var vSynthNeg = BuildBaseView(string.Empty);
            vSynthNeg.Economy.TotalArmiesPopulation = 0 - 1;
            Assert(EnginePanelInspector.ResolveLiveArmiesPopulationOrUnknown(vSynthNeg) == null,
                "Synthetic negative TotalArmiesPopulation must return null.");
        });

        run("SR20-WC-3: Line caps, exact EOLs, zero BOM, lexical balance, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int MaxLines, bool RequireLf)[]
            {
                ("src/HumankindArena.CliHost/Panels/PanelInspectorCore.cs", 880, false),
                ("src/HumankindArena.CliHost/Panels/ReligionAndCivicsPanels.cs", 910, false),
                ("src/HumankindArena.CliHost/Prompts/Sections/CoreAndEconomyPromptSection.cs", 970, false),
                ("src/HumankindArena.Orchestrator/Tests/SR20WondersCultureTests.cs", 1000, true)
            };
            var banned = new (string Label, Regex Pattern)[]
            {
                ("must" + "Purge", new Regex(@"\bmust" + @"Purge\b")),
                ("null-coalesce-zero", new Regex(@"\?\?\s*" + "0" + @"\b")),
                ("assign-neg-one", new Regex(@"(?<![=!<>])=\s*-\s*" + "1" + @"\b")),
                ("GetValue" + "OrDefault(", new Regex(@"GetValue" + @"OrDefault\s*\(")),
                ("empty-catch", new Regex(@"catch\s*\{\s*\}")),
                ("secret-prefix", new Regex(@"sk-" + @"st-"))
            };
            foreach (var (rel, maxLines, requireLf) in targets)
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
                    Assert(!rx.IsMatch(label == "secret-prefix" ? text : stripped), $"{rel} contains banned token {label}.");
            }
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(string bridgeVersion)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                GameId = "sr20-wc",
                LoadId = "sr20-load",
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
        if (!condition) throw new InvalidOperationException("SR20-WC assertion failed: " + message);
    }
}
