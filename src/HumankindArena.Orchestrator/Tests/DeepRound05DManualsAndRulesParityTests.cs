using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    public static void RunDeepRound05DTests(Action<string, Action> run)
    {
        run("DeepR5D-1: Every view_panel(tab=rules, targetId=...) and rules/<selector> link across all 7 manuals and EconomyAndTradePanels resolves cleanly in CurrentRulesPanel", () =>
        {
            string manualsDir = Path.Combine(TestProjectRoot, "manuals");
            string[] manualFiles = Directory.GetFiles(manualsDir, "*.md")
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToArray();
            Assert(manualFiles.Length == 7, $"Expected 7 manual chapters, found {manualFiles.Length}.");

            string economyPanelPath = Path.Combine(TestProjectRoot, "src", "HumankindArena.CliHost", "Panels", "EconomyAndTradePanels.cs");
            Assert(File.Exists(economyPanelPath), $"Missing {economyPanelPath}");

            var scanPaths = manualFiles.Concat(new[] { economyPanelPath }).ToArray();
            var viewPanelRulesRx = new Regex(
                @"view_panel\(\s*tab\s*=\s*\\?""rules\\?""\s*,\s*targetId\s*=\s*\\?""([^""\\]+)\\?""\s*\)",
                RegexOptions.CultureInvariant);
            var slashRulesRx = new Regex(
                @"(?<![A-Za-z0-9_./])rules/([A-Za-z0-9_:<>\-\|]+)",
                RegexOptions.CultureInvariant);

            var view = BuildBaseEra1View();
            view.Meta.GameId = "game-r5d-links";
            var rules = BuildSampleMatchRules("game-r5d-links");
            var live = BuildSampleEmpireLiveRules("game-r5d-links", view.Meta.EmpireIndex);
            var canonicalSet = new HashSet<string>(CurrentRulesPanel.SectionNames, StringComparer.Ordinal);

            int validatedSelectors = 0;
            var brokenLinks = new List<string>();
            var nonCanonicalLinks = new List<string>();

            foreach (string path in scanPaths)
            {
                string fileName = Path.GetFileName(path);
                string text = File.ReadAllText(path);

                var extracted = new List<string>();
                foreach (Match m in viewPanelRulesRx.Matches(text))
                    extracted.AddRange(m.Groups[1].Value.Split('|', StringSplitOptions.RemoveEmptyEntries));
                foreach (Match m in slashRulesRx.Matches(text))
                    extracted.AddRange(m.Groups[1].Value.Split('|', StringSplitOptions.RemoveEmptyEntries));

                foreach (string rawToken in extracted)
                {
                    string token = rawToken.Trim();
                    if (token.Length == 0) continue;

                    validatedSelectors++;
                    string probe = token.Contains("<keyword>", StringComparison.OrdinalIgnoreCase)
                        ? token.Replace("<keyword>", "buyout", StringComparison.OrdinalIgnoreCase)
                        : token;

                    string rendered = CurrentRulesPanel.Format(view, rules, live, probe);
                    if (rendered.Contains("unknown section", StringComparison.OrdinalIgnoreCase) ||
                        rendered.Contains("Match rules — unknown", StringComparison.OrdinalIgnoreCase))
                    {
                        brokenLinks.Add($"{fileName}:{token}");
                    }

                    bool isCanonical = canonicalSet.Contains(token) ||
                        token.StartsWith("formulas:", StringComparison.Ordinal);
                    if (!isCanonical)
                    {
                        nonCanonicalLinks.Add($"{fileName}:{token}");
                    }
                }
            }

            Assert(validatedSelectors >= 20,
                $"Expected at least 20 rules selector references across manuals & EconomyAndTradePanels, found {validatedSelectors}.");
            Assert(brokenLinks.Count == 0,
                $"Broken rules panel links found: {string.Join(", ", brokenLinks)}");
            Assert(nonCanonicalLinks.Count == 0,
                $"Non-canonical rules panel links remain in manuals/EconomyAndTradePanels: {string.Join(", ", nonCanonicalLinks)}");
        });

        run("DeepR5D-2: CurrentRulesPanel forgiving aliases route cleanly (era_stars, combat_military, trade_economy, endgame, etc.) while unknown sections still fail cleanly", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.GameId = "game-r5d-aliases";
            var rules = BuildSampleMatchRules("game-r5d-aliases");
            var live = BuildSampleEmpireLiveRules("game-r5d-aliases", view.Meta.EmpireIndex);

            (string Alias, string ExpectedHeader)[] cases =
            {
                ("era_stars", "## Match rules: eras_stars"),
                ("fame_stars", "## Match rules: eras_stars"),
                ("stars", "## Match rules: eras_stars"),
                ("progression", "## Match rules: eras_stars"),
                (" ERA_STARS ", "## Match rules: eras_stars"),
                ("combat_military", "## Match rules: combat_siege_air"),
                ("military", "## Match rules: combat_siege_air"),
                ("Combat_Military", "## Match rules: combat_siege_air"),
                ("trade_economy", "## Match rules: trade_resources"),
                ("trade", "## Match rules: trade_resources"),
                ("economy", "## Match rules: trade_resources"),
                ("endgame", "## Match rules: speed_endgame"),
                ("end_game", "## Match rules: speed_endgame"),
                ("victory", "## Match rules: speed_endgame"),
                ("speed", "## Match rules: speed_endgame"),
                ("EndGame", "## Match rules: speed_endgame")
            };

            foreach (var (alias, expectedHeader) in cases)
            {
                string rendered = CurrentRulesPanel.Format(view, rules, live, alias);
                Assert(rendered.Contains(expectedHeader, StringComparison.Ordinal) &&
                       !rendered.Contains("unknown section", StringComparison.OrdinalIgnoreCase),
                    $"Alias `{alias}` did not route to `{expectedHeader}`:\n{rendered}");
            }

            string invalid = CurrentRulesPanel.Format(view, rules, live, "totally_invalid_rules_section");
            Assert(invalid.Contains("unknown section `totally_invalid_rules_section`", StringComparison.Ordinal) &&
                   invalid.Contains("`speed_endgame`", StringComparison.Ordinal) &&
                   invalid.Contains("`eras_stars`", StringComparison.Ordinal),
                $"Unknown selector should still render unknown-section guidance:\n{invalid}");
        });

        run("DeepR5D-3: Final-era clarity (required 0 means final era reached; no further era advancement exists; era stars still grant Fame) in rules/summary and rules/eras_stars", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.GameId = "game-r5d-final-era";
            view.Meta.EndGameEraLimit = 6;
            view.EraAndCulture.CurrentEraIndex = 6;
            view.EraAndCulture.EraStarsEarned = 14;
            view.EraAndCulture.EraStarsRequired = 0;
            view.EraAndCulture.IsNextEraUnlocked = false;
            view.EraAndCulture.UnlockedFactionCount = 0;
            view.EraAndCulture.NextEraCultureOptions.Clear();

            var rules = BuildSampleMatchRules("game-r5d-final-era");
            rules.TimelineAndEras!.EndingEraIndex = 6;
            rules.TimelineAndEras.Eras.Add(new EraRuleDto
            {
                DefinitionName = "Era6",
                LocalizedName = "Contemporary",
                EraIndex = 6,
                EraStarsRequiredExact = 0m,
                TheoreticalTurnCount = 50,
                BaseGlobalEraThreshold = 2
            });

            string summary = CurrentRulesPanel.Format(view, rules, null, "summary");
            Assert(summary.Contains("Era 6 (final era reached)", StringComparison.Ordinal) &&
                   summary.Contains("required 0 (no further era advancement exists; era stars still grant Fame)", StringComparison.Ordinal),
                $"rules/summary must clarify final-era required 0 semantics:\n{summary}");

            string erasPanel = CurrentRulesPanel.Format(view, rules, null, "era_stars");
            Assert(erasPanel.Contains("Viewer Era 6: final era reached (`required 0` means no further era advancement exists; era stars still grant Fame).", StringComparison.Ordinal) &&
                   erasPanel.Contains("StarsRequired=0 (final era — no further era advancement; era stars still grant Fame)", StringComparison.Ordinal),
                $"rules/eras_stars must clarify final-era required 0 semantics:\n{erasPanel}");

            // Custom timeline final era (e.g., EndingEraIndex = 4) works with zero hardcoded Era 6 check.
            view.Meta.EndGameEraLimit = 4;
            view.EraAndCulture.CurrentEraIndex = 4;
            rules.TimelineAndEras.EndingEraIndex = 4;
            string customFinalSummary = CurrentRulesPanel.Format(view, rules, null, "summary");
            Assert(customFinalSummary.Contains("Era 4 (final era reached)", StringComparison.Ordinal) &&
                   customFinalSummary.Contains("no further era advancement exists; era stars still grant Fame", StringComparison.Ordinal),
                $"Custom timeline final era must not rely on hardcoded Era 6:\n{customFinalSummary}");

            // Non-final era must NOT emit the final-era notice.
            view.EraAndCulture.CurrentEraIndex = 2;
            view.EraAndCulture.EraStarsRequired = 7;
            rules.TimelineAndEras.EndingEraIndex = 6;
            string midEraSummary = CurrentRulesPanel.Format(view, rules, null, "summary");
            Assert(!midEraSummary.Contains("final era reached", StringComparison.Ordinal) &&
                   midEraSummary.Contains("required 7", StringComparison.Ordinal),
                $"Non-final era must not emit final-era notice:\n{midEraSummary}");
        });

        run("DeepR5D-4: Public end-game activation switches (enabled vs disabled, hidden withheld) and Pollution WorldSizeFactor effective threshold vs disabled status", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.GameId = "game-r5d-endgame";
            view.Meta.EndGame.Conditions = new List<EndGameConditionDto>
            {
                new() { TypeName = "TurnLimit", DefinitionName = "EndGameCondition_TurnLimit", IsEnabled = true, IsHidden = false, TurnLimit = 300 },
                new() { TypeName = "Pollution", DefinitionName = "EndGameCondition_Pollution", IsEnabled = true, IsHidden = false },
                new() { TypeName = "SpaceRace", DefinitionName = "EndGameCondition_SpaceRace", IsEnabled = false, IsHidden = false },
                new() { TypeName = "HiddenDebugEnd", DefinitionName = "EndGameCondition_HiddenDebug", IsEnabled = true, IsHidden = true }
            };
            view.Economy.PollutionEnabled = true;
            view.Economy.GlobalEndGamePollutionThreshold = 15000f;
            view.Economy.GlobalEndGamePollutionThresholdExact = 15000m;

            var rules = BuildSampleMatchRules("game-r5d-endgame");
            rules.EndGame!.Conditions = new List<EndGameConditionRuleDto>
            {
                new() { TypeName = "TurnLimit", DefinitionName = "EndGameCondition_TurnLimit", IsEnabled = true, TurnLimit = 300 },
                new() { TypeName = "Pollution", DefinitionName = "EndGameCondition_Pollution", IsEnabled = true },
                new() { TypeName = "SpaceRace", DefinitionName = "EndGameCondition_SpaceRace", IsEnabled = false }
            };
            rules.PollutionAndClimate!.IsPollutionDisabled = false;
            rules.PollutionAndClimate.WorldSizeFactorExact = 1.5m;
            rules.PollutionAndClimate.BaseEndGamePollutionThresholdExact = 10000m;
            rules.PollutionAndClimate.EffectiveEndGamePollutionThresholdExact = 15000m;

            string summaryEnabled = CurrentRulesPanel.Format(view, rules, null, "summary");
            Assert(summaryEnabled.Contains("EndGameDefinition activation switches, not progress", StringComparison.Ordinal) &&
                   summaryEnabled.Contains("enabled=[TurnLimit, Pollution]", StringComparison.Ordinal) &&
                   summaryEnabled.Contains("disabled=[SpaceRace]", StringComparison.Ordinal) &&
                   !summaryEnabled.Contains("HiddenDebugEnd", StringComparison.Ordinal) &&
                   summaryEnabled.Contains("Pollution threshold 15000 (effective = base 10000 x WorldSizeFactor 1.5)", StringComparison.Ordinal),
                $"rules/summary end-game switches & WorldSizeFactor pollution clarity mismatch:\n{summaryEnabled}");

            string speedEnabled = CurrentRulesPanel.Format(view, rules, null, "speed_endgame");
            Assert(speedEnabled.Contains("ActivationSwitches: enabled=[TurnLimit, Pollution] | disabled=[SpaceRace]", StringComparison.Ordinal) &&
                   speedEnabled.Contains("effectiveThreshold=15000 (base=10000, WorldSizeFactor=1.5)", StringComparison.Ordinal),
                $"rules/speed_endgame activation switches & WorldSizeFactor mismatch:\n{speedEnabled}");

            string polEnabled = CurrentRulesPanel.Format(view, rules, null, "pollution");
            Assert(polEnabled.Contains("Disabled: no", StringComparison.Ordinal) &&
                   polEnabled.Contains("WorldSizeFactor: 1.5", StringComparison.Ordinal) &&
                   polEnabled.Contains("EndGamePollutionCondition: enabled=yes", StringComparison.Ordinal),
                $"rules/pollution enabled condition detail mismatch:\n{polEnabled}");

            // Pollution disabled in match: summary, speed_endgame, and pollution must all clarify disabled status cleanly.
            rules.PollutionAndClimate.IsPollutionDisabled = true;
            view.Economy.PollutionEnabled = false;
            string summaryDisabled = CurrentRulesPanel.Format(view, rules, null, "summary");
            string speedDisabled = CurrentRulesPanel.Format(view, rules, null, "speed_endgame");
            string polDisabled = CurrentRulesPanel.Format(view, rules, null, "pollution");
            Assert(summaryDisabled.Contains("Pollution end condition: disabled in this match (pollution system disabled).", StringComparison.Ordinal) &&
                   !summaryDisabled.Contains("Pollution threshold 15000", StringComparison.Ordinal) &&
                   speedDisabled.Contains("pollutionSystem=DISABLED (inactive in this match)", StringComparison.Ordinal) &&
                   polDisabled.Contains("Disabled: yes", StringComparison.Ordinal) &&
                   polDisabled.Contains("Pollution is DISABLED in this match", StringComparison.Ordinal),
                $"Disabled pollution status mismatch:\n---summary---\n{summaryDisabled}\n---speed---\n{speedDisabled}\n---pol---\n{polDisabled}");

            // EconomyAndTradePanels must point to canonical speed_endgame & pollution (never stale targetId="endgame").
            view.Economy.PollutionEnabled = true;
            string econPanel = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econPanel.Contains("view_panel(tab=\"rules\", targetId=\"speed_endgame\")", StringComparison.Ordinal) &&
                   econPanel.Contains("view_panel(tab=\"rules\", targetId=\"pollution\")", StringComparison.Ordinal) &&
                   !econPanel.Contains("targetId=\"endgame\"", StringComparison.Ordinal),
                $"EconomyAndTradePanels must use canonical speed_endgame & pollution selectors:\n{econPanel}");
        });

        run("DeepR5D-5: Manual hygiene & anti-hardcoding parity — charter 14,960..15,580 chars, all 7 manuals <= 900 chars/line, stale hardcoded constants scrubbed", () =>
        {
            string manualsDir = Path.Combine(TestProjectRoot, "manuals");
            string[] files = Directory.GetFiles(manualsDir, "*.md").OrderBy(f => f, StringComparer.Ordinal).ToArray();
            Assert(files.Length == 7, $"Expected 7 manuals, found {files.Length}.");

            foreach (string path in files)
            {
                string[] lines = File.ReadAllLines(path);
                int maxLen = lines.Length == 0 ? 0 : lines.Max(l => l.Length);
                Assert(maxLen <= 900, $"{Path.GetFileName(path)} exceeded 900 chars/line (max={maxLen}).");
            }

            string m00 = File.ReadAllText(Path.Combine(manualsDir, "00_core_rules_charter.md"));
            string m01 = File.ReadAllText(Path.Combine(manualsDir, "01_neolithic_and_era_evolution.md"));
            string m02 = File.ReadAllText(Path.Combine(manualsDir, "02_settlements_districts_and_economy.md"));
            string m03 = File.ReadAllText(Path.Combine(manualsDir, "03_military_movement_and_combat_commander.md"));
            string m04 = File.ReadAllText(Path.Combine(manualsDir, "04_diplomacy_grievances_and_war_support.md"));
            string m05 = File.ReadAllText(Path.Combine(manualsDir, "05_technology_civics_religion_and_wonders.md"));
            string m06 = File.ReadAllText(Path.Combine(manualsDir, "06_action_tools_and_protocol_reference.md"));

            Assert(m00.Length is >= 14_960 and <= 15_580,
                $"manuals/00_core_rules_charter.md must stay strictly within 14,960..15,580 chars (got {m00.Length}).");
            Assert(m02.Length > 16_000,
                $"manuals/02_settlements_districts_and_economy.md must stay > 16,000 chars (got {m02.Length}).");

            // Stale hardcoded constants and broken selectors must stay purged across all 7 manuals.
            Assert(!m00.Contains("+100 Fame", StringComparison.Ordinal) &&
                   !m00.Contains("applies `-10`", StringComparison.Ordinal) &&
                   !m00.Contains("grant `+5` Stability", StringComparison.Ordinal),
                "manuals/00 still contains scrubbed hardcoded Fame/Stability constants.");
            Assert(!m01.Contains("resets (`0/7`)", StringComparison.Ordinal) &&
                   !m01.Contains("reset (`0/3`)", StringComparison.Ordinal) &&
                   !m01.Contains("base `100 / 200 / 300`", StringComparison.Ordinal) &&
                   !m01.Contains("Era-6 `21` Era Stars", StringComparison.Ordinal) &&
                   !m01.Contains("targetId=\"era_stars\"", StringComparison.Ordinal),
                "manuals/01 still contains scrubbed era-star hardcoded counts or broken era_stars link.");
            Assert(!m02.Contains("standard speed uses `GrowthLimit = 100`", StringComparison.Ordinal) &&
                   !m02.Contains("removing `-16` Food/t", StringComparison.Ordinal) &&
                   !m02.Contains("Base Settlement (`+40`)", StringComparison.Ordinal) &&
                   !m02.Contains("ResourceDepositSupremacyRatio = 0.50", StringComparison.Ordinal) &&
                   !m02.Contains("targetId=\"game_speed\"", StringComparison.Ordinal),
                "manuals/02 still contains scrubbed hardcoded Stability/Growth/Supremacy constants or non-canonical game_speed link.");
            Assert(!m03.Contains("targetId=\"combat_military\"", StringComparison.Ordinal) &&
                   !m03.Contains("1-turn `MaxMP` halved", StringComparison.Ordinal),
                "manuals/03 still contains broken combat_military link or hardcoded retreat duration.");
            Assert(!m04.Contains("targetId=\"trade_economy\"", StringComparison.Ordinal) &&
                   !m04.Contains("flat `+5` Stability", StringComparison.Ordinal),
                "manuals/04 still contains broken trade_economy link or hardcoded Luxury Stability.");
            Assert(!m05.Contains("targetId=\"research_civics\"", StringComparison.Ordinal) &&
                   !m05.Contains("[`+5` Stab]", StringComparison.Ordinal),
                "manuals/05 still contains broken research_civics link or hardcoded Garrison Stability.");
            Assert(!m06.Contains("game_speed|endgame|era_stars", StringComparison.Ordinal),
                "manuals/06 still contains the old broken rules selector list.");
            foreach (string section in CurrentRulesPanel.SectionNames)
            {
                Assert(m06.Contains(section, StringComparison.Ordinal),
                    $"manuals/06 must list canonical CurrentRulesPanel section `{section}`.");
            }
        });

        run("DeepR5D-6: Round 5D C# files respect strict line caps (CurrentRulesPanel.Sections.cs <= 900, all <= 980)", () =>
        {
            (string RelPath, int Cap)[] owned =
            {
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.cs", 900),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs", 900),
                ("src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs", 980),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound05DManualsAndRulesParityTests.cs", 980)
            };

            foreach (var (rel, cap) in owned)
            {
                Assert(V065FileExists(rel), $"Round 5D file missing: {rel}");
                int lines = V065LineCount(rel);
                Assert(lines > 0 && lines <= cap, $"File {rel} has {lines} lines (cap {cap}).");
            }
        });
    }
}
