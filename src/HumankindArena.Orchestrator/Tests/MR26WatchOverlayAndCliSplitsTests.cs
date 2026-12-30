using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-26 Beta verification suite (WebDashboard W1/W2/W4, 4 CliHost partial class splits,
/// MR25-P2-1 stability glossary note, OverlayHud Era-6 &amp; action parity, MR25 §3 hygiene).
/// </summary>
public static class MR26WatchOverlayAndCliSplitsTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR26-Beta-1: 4 CliHost partial splits stay <= 860L, keep pinned helpers intact, and emit MR25-P2-1 stability glossary note", () =>
        {
            string root = FindRepoRoot();
            var splits = new (string Primary, string Partial)[]
            {
                ("src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs", "src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.Breakdowns.cs"),
                ("src/HumankindArena.CliHost/Map/MapCityLens.cs", "src/HumankindArena.CliHost/Map/MapCityLens.Placements.cs"),
                ("src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.cs", "src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.Descriptions.cs"),
                ("src/HumankindArena.CliHost/Localization/LocalizationCore.cs", "src/HumankindArena.CliHost/Localization/LocalizationCore.Narrative.cs")
            };

            foreach (var (primaryRel, partialRel) in splits)
            {
                string primaryPath = Path.Combine(root, primaryRel.Replace('/', Path.DirectorySeparatorChar));
                string partialPath = Path.Combine(root, partialRel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(primaryPath), $"Missing primary split file: {primaryRel}");
                Assert(File.Exists(partialPath), $"Missing partial split file: {partialRel}");
                int primaryLines = File.ReadAllLines(primaryPath).Length;
                int partialLines = File.ReadAllLines(partialPath).Length;
                Assert(primaryLines <= 860, $"{primaryRel} must stay <= 860L after split, got {primaryLines}L.");
                Assert(partialLines > 20 && partialLines <= 400, $"{partialRel} has unexpected line count {partialLines}L.");
            }

            string locCore = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Localization/LocalizationCore.cs"));
            Assert(locCore.Contains("TruncateAtWordBoundary(", StringComparison.Ordinal),
                "LocalizationCore.cs must retain TruncateAtWordBoundary( for existing test pin.");

            string catPrimary = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.cs"));
            string catPartial = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.Descriptions.cs"));
            foreach (var (name, code) in new[] { ("CityBuildMenuFormatters.cs", catPrimary), ("CityBuildMenuFormatters.Descriptions.cs", catPartial) })
            {
                Assert(!code.Contains("LocalEmpire", StringComparison.Ordinal) &&
                       !code.Contains("EffectMapper", StringComparison.Ordinal),
                    $"{name} must contain zero LocalEmpire or EffectMapper references.");
                foreach (Match m in Regex.Matches(code, @"ResolveOfficialDescription\([^;]*\)", RegexOptions.CultureInvariant))
                {
                    Assert(m.Value.Contains("includeFlavorLore: false", StringComparison.Ordinal),
                        $"{name} ResolveOfficialDescription call missing includeFlavorLore: false -> {m.Value}");
                }
            }
            Assert(catPrimary.Contains("FormatCatalogItemDescription", StringComparison.Ordinal) &&
                   catPrimary.Contains("TruncateAtCleanBoundary", StringComparison.Ordinal) &&
                   catPrimary.Contains("StripFlavorLoreParenthetical", StringComparison.Ordinal),
                "CityBuildMenuFormatters.cs must retain FormatCatalogItemDescription, TruncateAtCleanBoundary, and StripFlavorLoreParenthetical.");

            // MR25-P2-1: native label preserved verbatim, glossary note emitted for EmpireStability_Stable only.
            var view = BuildStabilityTestView("EmpireStability_Stable", 85m);
            string stableEco = EnginePanelInspector.InspectPanel(view, "economy", null);
            string expectedLabel = OfficialEnglishLocalization.FormatDefinitionLabel(null, "EmpireStability_Stable");
            Assert(stableEco.Contains($"EmpireStability=85({expectedLabel})", StringComparison.Ordinal),
                "Economy panel must preserve native EmpireStability_Stable label verbatim.");
            Assert(stableEco.Contains("Stability Label Note", StringComparison.Ordinal) &&
                   stableEco.Contains("\"Strained\"", StringComparison.Ordinal) &&
                   stableEco.Contains("EmpireStability_Stable", StringComparison.Ordinal),
                "Economy panel must include MR25-P2-1 glossary note for EmpireStability_Stable.");

            var veryStableView = BuildStabilityTestView("EmpireStability_VeryStable", 95m);
            string veryStableEco = EnginePanelInspector.InspectPanel(veryStableView, "economy", null);
            Assert(!veryStableEco.Contains("Stability Label Note", StringComparison.Ordinal),
                "Stability Label Note should stay omitted when EmpireStability_VeryStable is active.");
        });

        run("MR26-Beta-2: watch.js is zero-XSS, renders lateGame & tieBreakAuditBadge without re-sorting standings, and maps W4 tool keys", () =>
        {
            string root = FindRepoRoot();
            string watchJs = File.ReadAllText(Path.Combine(root, "src/HumankindArena.WebDashboard/wwwroot/watch.js"));
            string watchCjs = File.ReadAllText(Path.Combine(root, "src/HumankindArena.WebDashboard/tests/watch.cjs"));

            string[] bannedSinks =
            {
                "inner" + "HTML",
                "outer" + "HTML",
                "document." + "write",
                "ev" + "al(",
                "new " + "Function",
                "insertAdjacent" + "HTML"
            };
            foreach (string sink in bannedSinks)
                Assert(!watchJs.Contains(sink, StringComparison.Ordinal), $"Forbidden DOM/JS sink in watch.js: {sink}");

            foreach (string token in new[]
                     {
                         "lateGame", "nuclearStrikes", "turnsUntilDetonation", "coherentLateGame", "lateGameStrip",
                         "tieBreakAuditBadge",
                         "truncated-tie-order-differs-from-decimal",
                         "native-order-differs-from-truncated-tie-rule",
                         "culture_transition", "claim_wonder", "congress_action", "consulate_action",
                         "minor_action", "agent_action", "army_cursor_order"
                     })
            {
                Assert(watchJs.Contains(token, StringComparison.Ordinal), $"watch.js missing expected MR-26 token: {token}");
            }

            Assert(!Regex.IsMatch(watchJs, @"standings\s*\.sort\s*\(", RegexOptions.CultureInvariant),
                "watch.js must never re-sort authoritative end.standings.");
            Assert(watchJs.Contains("f.lateGame", StringComparison.Ordinal),
                "watch.js rememberLive revision must include f.lateGame.");
            Assert(watchCjs.Contains("--self-test", StringComparison.Ordinal) &&
                   watchCjs.Contains("turnsUntilDetonation", StringComparison.Ordinal) &&
                   watchCjs.Contains("tieBreakAuditBadge", StringComparison.Ordinal),
                "tests/watch.cjs must include MR-26 W1/W2 self-test coverage.");
        });

        run("MR26-Beta-3: OverlayHud omits /0 on Era 6 final era and ActionSummaryFormatter covers exact Bridge culture & nuclear actions", () =>
        {
            string root = FindRepoRoot();
            string rendering = File.ReadAllText(Path.Combine(root, "src/HumankindArena.OverlayHud/TopLeftOverlayForm.Rendering.cs"));
            Assert(rendering.Contains("emp.EraStarsRequired > 0", StringComparison.Ordinal) &&
                   rendering.Contains("$\"★{emp.EraStarsCount}/{emp.EraStarsRequired}\"", StringComparison.Ordinal) &&
                   rendering.Contains("$\"★{emp.EraStarsCount}\"", StringComparison.Ordinal) &&
                   !rendering.Contains("名望{emp.Fame:F0} ★{emp.EraStarsCount}/{emp.EraStarsRequired}", StringComparison.Ordinal),
                "TopLeftOverlayForm.Rendering.cs must omit /0 when EraStarsRequired <= 0.");

            string formatter = File.ReadAllText(Path.Combine(root, "src/HumankindArena.OverlayHud/ActionSummaryFormatter.cs"));
            foreach (string action in new[]
                     {
                         "evolve_culture", "transcend_culture", "adopt_culture",
                         "confirm_culture_change", "cancel_culture_change",
                         "missile_strike", "nuclear_strike"
                     })
            {
                Assert(formatter.Contains($"case \"{action}\":", StringComparison.Ordinal),
                    $"ActionSummaryFormatter.cs missing explicit case arm for exact Bridge action '{action}'.");
            }
        });

        run("MR26-Beta-4: MR25 §3 line hygiene across all Beta modified and created C# files (<= 900L, balanced braces, zero silent catches, zero null-coalesce-zero)", () =>
        {
            string root = FindRepoRoot();
            string[] files =
            {
                "src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs",
                "src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.Breakdowns.cs",
                "src/HumankindArena.CliHost/Map/MapCityLens.cs",
                "src/HumankindArena.CliHost/Map/MapCityLens.Placements.cs",
                "src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.cs",
                "src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.Descriptions.cs",
                "src/HumankindArena.CliHost/Localization/LocalizationCore.cs",
                "src/HumankindArena.CliHost/Localization/LocalizationCore.Narrative.cs",
                "src/HumankindArena.OverlayHud/TopLeftOverlayForm.Rendering.cs",
                "src/HumankindArena.OverlayHud/ActionSummaryFormatter.cs",
                "src/HumankindArena.Orchestrator/Tests/MR26WatchOverlayAndCliSplitsTests.cs"
            };

            string bannedNullZero = "?" + "? 0";
            foreach (string rel in files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing Beta C# file: {rel}");
                string[] lines = File.ReadAllLines(full);
                Assert(lines.Length <= 900, $"{rel} exceeds 900L hygiene cap ({lines.Length}L).");

                string raw = File.ReadAllText(full);
                string stripped = StripCommentsAndStrings(raw);
                Assert(!stripped.Contains(bannedNullZero, StringComparison.Ordinal),
                    $"{rel} must not contain null-coalesce-zero fallback.");
                Assert(!Regex.IsMatch(stripped, @"catch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant),
                    $"{rel} must not contain empty/silent catch blocks.");

                int depth = 0;
                foreach (char ch in stripped)
                {
                    if (ch == '{') depth++;
                    else if (ch == '}') depth--;
                    Assert(depth >= 0, $"{rel} has unmatched closing brace.");
                }
                Assert(depth == 0, $"{rel} has unmatched opening brace (depth={depth}).");
            }
        });
    }

    private static EmpireCompleteHumanView BuildStabilityTestView(string stabilityDefName, decimal stabilityValue) =>
        new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = ArenaRelease.Current,
                GameId = "game-mr26",
                LoadId = "load-mr26",
                SandboxFrame = 260,
                Turn = 296,
                WorldWidth = 76,
                WorldHeight = 43,
                WorldWrap = true,
                EmpireIndex = 0,
                EmpireName = "Empire0",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                IsInBattle = false,
                FameLeaderboardEnabled = true,
                OwnFameExact = 5000m,
                OwnFameRank = 0,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Empire0", IsSelf = true, IsAlive = true, EraIndex = 3, Rank = 0 }
                },
                EmpireInfo = new EmpireInfoExtraDto
                {
                    EmpireStability = (float)stabilityValue,
                    EmpireStabilityExact = stabilityValue,
                    EmpireStabilityDefinitionName = stabilityDefName
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 3,
                CurrentEraName = "Medieval",
                CurrentFactionName = "Civilization_Era3_Franks",
                CurrentFactionLocalizedName = "Franks",
                EraStarsEarned = 7,
                EraStarsRequired = 7
            },
            Economy = new EconomyAndResourcesState
            {
                CityCap = 5,
                CityCountingTowardCap = 3,
                Stability = (float)stabilityValue
            }
        };

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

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
        if (!condition) throw new InvalidOperationException("MR26-Beta assertion failed: " + message);
    }
}
