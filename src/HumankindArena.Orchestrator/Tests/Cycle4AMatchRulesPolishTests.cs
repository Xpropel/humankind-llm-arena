using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunCycle4AMatchRulesPolishTests(Action<string, Action> Run)
    {
        Run("Cycle4A: CurrentRulesPanel formats open-ended BattleConfigTables with ContenderUnitsCount axis and renders CombatDamageIntervals", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.GameId = "game-live-4a";
            var rules = BuildSampleMatchRules("game-live-4a");
            rules.CombatSiegeAndNukes!.BattleConfigTables = new()
            {
                new()
                {
                    Name = "GroundBattleArenaDepth",
                    MinimumValue = 5,
                    Ranges = new()
                    {
                        new() { RangeStart = 1, RangeEnd = 4, Value = 7 },
                        new() { RangeStart = 5, RangeEnd = 8, Value = 9 },
                        new() { RangeStart = 9, RangeEnd = -1, Value = 12 }
                    }
                }
            };
            rules.CombatSiegeAndNukes.CombatDamageIntervals = new()
            {
                new() { StrengthDelta = -4, MinDamageExact = 5m, MaxDamageExact = 25m },
                new() { StrengthDelta = 0, MinDamageExact = 12m, MaxDamageExact = 28m },
                new() { StrengthDelta = 16, MinDamageExact = 100m, MaxDamageExact = 100m },
                new() { StrengthDelta = 17, MinDamageExact = null, MaxDamageExact = null }
            };

            string combat = CurrentRulesPanel.Format(view, rules, null, "combat_siege_air");
            Assert(combat.Contains("Battle Arena & Turn Tables (keyed by ContenderUnitsCount)"),
                "BattleConfigTables header must explicitly name the ContenderUnitsCount axis.");
            Assert(combat.Contains("[1..4]->7") && combat.Contains("[5..8]->9") && combat.Contains("[9+]->12"),
                "BattleConfigTables must keep closed ranges [1..4]->7 intact and format open-ended RangeEnd < 0 as [9+]->12.");
            Assert(!combat.Contains("[9..-1]->12"),
                "Open-ended RangeEnd == -1 must never render as [9..-1]->12.");
            Assert(combat.Contains("Combat Strength Differential Damage Table (Ground / Naval / Air Dogfight / Anti-Air)") &&
                   combat.Contains("-4:5..25") && combat.Contains("0:12..28") &&
                   combat.Contains("+16:100..100") && combat.Contains("+17:unknown..unknown"),
                "CombatDamageIntervals must preserve negative, zero, positive, and unknown readings cleanly.");
        });

        Run("Cycle4A: MatchRulesExtractor distinguishes RPN Source/Target, filters Cheat_/Debug_, sanitizes markup/%Keys, and fixes all 4 DB lookups", () =>
        {
            string extMain = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "Extractors", "MatchRulesExtractor.cs"));
            string extFormulas = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "Extractors", "MatchRulesExtractor.Formulas.cs"));
            string extMainCode = StripCSharpComments(extMain);
            string extFormulasCode = StripCSharpComments(extFormulas);

            // 1. Source vs Target entity prefix separation in RPN decompiler.
            Assert(extFormulasCode.Contains("ResolveRpnEntityScope") &&
                   extFormulasCode.Contains("Operation.GetPropertyFromSource") &&
                   extFormulasCode.Contains("Operation.GetPropertyFromTarget") &&
                   extFormulasCode.Contains("sameType") &&
                   extFormulas.Contains("\"Source\"") && extFormulas.Contains("\"Target\"") &&
                   extFormulas.Contains("\"Source(\"") && extFormulas.Contains("\"Target(\""),
                "RPN decompiler must distinguish Source vs Target entity prefixes when both entities share a type or differ.");

            // 2. Cheat_* / Debug_* filtering and real Illegitimacy over-city-cap descriptor.
            Assert(extFormulasCode.Contains("IsInternalDebugDescriptor") &&
                   extFormulas.Contains("\"Cheat_\"") && extFormulas.Contains("\"Debug_\""),
                "MatchRulesExtractor must filter Cheat_* and Debug_* descriptors out of RuleDescriptors.");
            Assert(extMain.Contains("\"IllegitimacyDescriptorName\"") &&
                   !extMainCode.Contains("GodCityCapDescriptor"),
                "OverCityCap must read DepartmentOfCulture.IllegitimacyDescriptorName instead of GodCityCapDescriptor (Cheat_CityCap).");

            // 3. Markup, icon token, and %LocKey sanitization.
            foreach (string token in new[]
                     {
                         "FoodColored", "CultureColored", "PublicOrderColored", "Morale",
                         "PopulationColored", "CombatStrength", "AttackRange", "StealthValue",
                         "MoneyColored", "IndustryColored", "ScienceColored", "Bulletpoint",
                         "HtmlTagRegex", "LocKeyTokenRegex", "LocalizationResolver.LocalizeKey", "HumanizeUnresolvedLocKey"
                     })
            {
                Assert(extFormulas.Contains(token, StringComparison.Ordinal),
                    $"MatchRulesExtractor sanitizer is missing required token/helper '{token}'.");
            }

            // 4. All 4 previously empty live collections use verified runtime types/containers.
            Assert(extFormulasCode.Contains("typeof(DiplomaticStateType)") &&
                   !extFormulasCode.Contains("typeof(DiplomaticState)") &&
                   extFormulasCode.Contains("EffectDiplomacyAllOutWarName") &&
                   extFormulasCode.Contains("FiDiploAbilityFlagToCheck") &&
                   extFormulasCode.Contains("DiploConsulatHelperType"),
                "DiplomaticStateDescriptors must use DiplomaticStateType and native DiplomaticState_War/DiplomaticAbilityHelper/DiplomaticConsulatHelper descriptors.");
            Assert(extMainCode.Contains("Databases.GetDatabase<MinorFactionSpawnerDefinition>(false)") &&
                   extMainCode.Contains("is CrisisSpawnerDefinition"),
                "CrisisSpawners must query the MinorFactionSpawnerDefinition base database filtered to CrisisSpawnerDefinition.");
            Assert(extFormulasCode.Contains("Databases.GetDatabase<CulturalProximityDefinition>(false)") &&
                   extFormulasCode.Contains("FiDeptDevCulturalProximities") &&
                   extMain.Contains("\"culturalProximityDefinitions\""),
                "CulturalProximityBrackets must query CulturalProximityDefinition DB with DepartmentOfDevelopment.culturalProximityDefinitions fallback.");
            Assert(extFormulasCode.Contains("Databases.GetDatabase<MinorFactionEraDefinition>(false)") &&
                   extFormulasCode.Contains("FiMinorEraDefsArray") &&
                   extMain.Contains("\"minorFactionEraDefinitions\"") &&
                   extFormulasCode.Contains("SafeGetCrisisSpawner"),
                "MinorEraRules must query MinorFactionEraDefinition DB with MinorFactionManager.minorFactionEraDefinitions fallback and null-safe spawner reads.");

            // 5. Native combat damage interval table + strict bridge hygiene.
            Assert(extMain.Contains("BattleAbilityHelper") &&
                   extMain.Contains("\"damageInterval\"") &&
                   extMainCode.Contains("CombatDamageIntervals"),
                "CombatSiegeAndNukes must forward live BattleAbilityHelper.damageInterval without hardcoding.");
            foreach (string forbidden in new[] { "LocalEmpire", "EffectMapper", "DefinitionInspector" })
            {
                Assert(!extMainCode.Contains(forbidden, StringComparison.Ordinal) &&
                       !extFormulasCode.Contains(forbidden, StringComparison.Ordinal),
                    $"MatchRulesExtractor must never reference forbidden token '{forbidden}'.");
            }
        });

        Run("Cycle4A: DefinitionInspector.Society resolves ideology section DescriptorEvaluations cleanly with zero EffectMapper/LocalEmpire and <=900 line hygiene", () =>
        {
            string societyPath = Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "DefinitionInspector.Society.cs");
            string societyCode = StripCSharpComments(File.ReadAllText(societyPath));

            Assert(societyCode.Contains("Databases.GetDatabase<DescriptorEvaluation>(false)") &&
                   societyCode.Contains("SimulationEventEffect_ApplyDescriptor") &&
                   societyCode.Contains("CollectIdeologySectionEffects") &&
                   societyCode.Contains("EvaluateSocietyDescriptorLines") &&
                   societyCode.Contains("PromoteInlineEffectLines") &&
                   societyCode.Contains("MatchRulesExtractor.CleanRichText"),
                "DefinitionInspector.Society.cs must resolve ideology section descriptors via Databases.GetDatabase<DescriptorEvaluation>(false), clean markup, and promote them into EffectLines.");
            Assert(!societyCode.Contains("EffectMapper", StringComparison.Ordinal),
                "DefinitionInspector.Society.cs must contain zero EffectMapper references.");
            Assert(!societyCode.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase),
                "DefinitionInspector.Society.cs must contain zero LocalEmpire references.");

            string contracts = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "HumankindArena.Contracts", "MatchRulesModels.cs"));
            Assert(!contracts.Contains("= -1") && !contracts.Contains("= true") && !contracts.Contains("= false"),
                "MatchRulesModels.cs must remain free of synthetic scalar defaults.");

            foreach (string relPath in new[]
                     {
                         Path.Combine("src", "HumankindArena.Contracts", "MatchRulesModels.cs"),
                         Path.Combine("src", "HumankindLLMBridge", "Extractors", "MatchRulesExtractor.cs"),
                         Path.Combine("src", "HumankindLLMBridge", "Extractors", "MatchRulesExtractor.Formulas.cs"),
                         Path.Combine("src", "HumankindLLMBridge", "DefinitionInspector.Society.cs"),
                         Path.Combine("src", "HumankindArena.CliHost", "Panels", "CurrentRulesPanel.cs"),
                         Path.Combine("src", "HumankindArena.CliHost", "Panels", "CurrentRulesPanel.Sections.cs"),
                         Path.Combine("src", "HumankindArena.Orchestrator", "Tests", "Cycle4AMatchRulesPolishTests.cs")
                     })
            {
                int lines = File.ReadAllLines(Path.Combine(TestProjectRoot, relPath)).Length;
                Assert(lines <= 900, $"Cycle 4A owned file {relPath} exceeded 900-line limit ({lines} lines).");
            }
        });
    }
}
