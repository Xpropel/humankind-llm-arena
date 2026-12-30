using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-02 tests for EmpireStrategicMemoryStore shared constants & policy-aware rendering,
/// PromptCompaction / TurnPromptAssembler / section HighCapacity1M70 wiring, DynamicActionSchemaPersonalizer
/// unclipped live diplomacy hints, and ActionAvailabilityHelpers scaled reason length.
/// </summary>
public static class SR02PromptSchemaTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR02-1: EmpireStrategicMemoryStore exposes public constants, PromptMemoryRenderer uses them, and RenderForPrompt(nb, policy) scales cleanly", () =>
        {
            Assert(EmpireStrategicMemoryStore.MaxChronicleEntriesInPrompt == 25 &&
                   EmpireStrategicMemoryStore.MaxChronicleEntriesStored == 250 &&
                   EmpireStrategicMemoryStore.MaxPinnedMilestones == 40 &&
                   EmpireStrategicMemoryStore.MaxPinEntryChars == 280,
                "EmpireStrategicMemoryStore public constants mismatch.");

            string root = FindRepoRoot();
            string rendererSrc = File.ReadAllText(
                Path.Combine(root, "src/HumankindArena.CliHost/Prompts/PromptMemoryRenderer.cs"),
                Encoding.UTF8);
            Assert(rendererSrc.Contains("EmpireStrategicMemoryStore.MaxPinnedMilestones", StringComparison.Ordinal) &&
                   rendererSrc.Contains("EmpireStrategicMemoryStore.MaxChronicleEntriesStored", StringComparison.Ordinal) &&
                   rendererSrc.Contains("EmpireStrategicMemoryStore.MaxChronicleEntriesInPrompt", StringComparison.Ordinal) &&
                   !rendererSrc.Contains("`{total}/40`", StringComparison.Ordinal) &&
                   !rendererSrc.Contains("`{nb.PinnedMilestones.Count}`/40", StringComparison.Ordinal) &&
                   !rendererSrc.Contains("`{nb.TurnChronicle.Count}`/250", StringComparison.Ordinal) &&
                   !rendererSrc.Contains("Math.Min(25, total)", StringComparison.Ordinal),
                "PromptMemoryRenderer.cs must reuse EmpireStrategicMemoryStore constants instead of hardcoded 40/250/25.");

            var nb = new EmpireStrategicNotebookDto
            {
                EmpireIndex = 0,
                LastUpdatedTurn = 202,
                PinnedMilestones = Enumerable.Range(1, 40).Select(i => $"[T{i}] Pin #{i}").ToList(),
                TurnChronicle = Enumerable.Range(1, 25).Select(i => $"[T{177 + i}] Entry #{i} " + new string('z', 100)).ToList()
            };
            string legOut = EmpireStrategicMemoryStore.RenderForPrompt(nb, PromptBudgetPolicy.Legacy80K);
            string baseOut = EmpireStrategicMemoryStore.RenderForPrompt(nb);
            string hiOut = EmpireStrategicMemoryStore.RenderForPrompt(nb, PromptBudgetPolicy.HighCapacity1M70);
            Assert(legOut == baseOut,
                "RenderForPrompt(nb, Legacy80K) must remain byte-identical to RenderForPrompt(nb).");
            Assert(hiOut.Contains("Pin #1", StringComparison.Ordinal) &&
                   hiOut.Contains("Pin #40", StringComparison.Ordinal) &&
                   hiOut.Contains("Entry #1", StringComparison.Ordinal) &&
                   hiOut.Contains("Entry #25", StringComparison.Ordinal) &&
                   !hiOut.Contains("older one-line digests", StringComparison.Ordinal),
                "RenderForPrompt(nb, HighCapacity1M70) must render all 40 pins and 25 chronicle entries without digest truncation.");
        });

        run("SR02-2: PromptBudgetPolicy SR-02 resolvers scale strictly across Legacy80K, 500K/70%, and HighCapacity1M70", () =>
        {
            var leg = PromptBudgetPolicy.Legacy80K;
            var mid = PromptBudgetPolicy.FromContextWindow(500_000, 0.70, true);
            var hi = PromptBudgetPolicy.HighCapacity1M70;

            var legMenu = leg.ResolveCompactBuildMenuLimits();
            var midMenu = mid.ResolveCompactBuildMenuLimits();
            var hiMenu = hi.ResolveCompactBuildMenuLimits();
            Assert(legMenu == (5, 4, 3, 3) &&
                   hiMenu == (24, 24, 16, 16) &&
                   midMenu.Districts > legMenu.Districts && midMenu.Districts < hiMenu.Districts &&
                   midMenu.Infras > legMenu.Infras && midMenu.Infras < hiMenu.Infras &&
                   midMenu.Units > legMenu.Units && midMenu.Units < hiMenu.Units &&
                   midMenu.Projects > legMenu.Projects && midMenu.Projects < hiMenu.Projects,
                $"CompactBuildMenu scaling mismatch: leg={legMenu} mid={midMenu} hi={hiMenu}.");

            Assert(leg.ResolveMaxBuildMenuCharsPerCity() == PromptBudget.MaxBuildMenuCharsPerCity &&
                   hi.ResolveMaxBuildMenuCharsPerCity() == 3_500 &&
                   leg.ResolveMaxMinorFactionsShown(2, 30) == 5 && hi.ResolveMaxMinorFactionsShown(2, 30) == 24 &&
                   leg.ResolveMaxMinorFactionsShown(0, 30) == 30 && hi.ResolveMaxMinorFactionsShown(0, 30) == 30 &&
                   leg.ResolveTradeOfferSummaryLimits(true) == (8, 4) && hi.ResolveTradeOfferSummaryLimits(true) == (24, 16) &&
                   leg.ResolveTradeOfferSummaryLimits(false).MaxBought == 4 && hi.ResolveTradeOfferSummaryLimits(false).MaxBought == 24 &&
                   leg.ResolveMaxForeignUnitsShown(true) == 2 && hi.ResolveMaxForeignUnitsShown(true) == 8 &&
                   leg.ResolveMaxForeignUnitsShown(false) == 5 && hi.ResolveMaxForeignUnitsShown(false) == 16,
                "SR-02 PromptBudgetPolicy helper bounds diverged.");

            var legL2 = leg.ResolveL2SubSectionCaps(0);
            var midL2 = mid.ResolveL2SubSectionCaps(0);
            var hiL2 = hi.ResolveL2SubSectionCaps(0);
            Assert(legL2 == (PromptBudget.MaxL22Chars, PromptBudget.MaxL23Chars, PromptBudget.MaxL25Chars, PromptBudget.MaxL26Chars, PromptBudget.MaxL27Chars, PromptBudget.MaxL28Chars) &&
                   hiL2 == (12_000, 28_000, 16_000, 28_000, 12_000, 20_000) &&
                   midL2.L22 > legL2.L22 && midL2.L22 < hiL2.L22 &&
                   midL2.L23 > legL2.L23 && midL2.L23 < hiL2.L23 &&
                   midL2.L25 > legL2.L25 && midL2.L25 < hiL2.L25 &&
                   midL2.L26 > legL2.L26 && midL2.L26 < hiL2.L26 &&
                   midL2.L27 > legL2.L27 && midL2.L27 < hiL2.L27 &&
                   midL2.L28 > legL2.L28 && midL2.L28 < hiL2.L28,
                $"ResolveL2SubSectionCaps scaling mismatch: leg={legL2} mid={midL2} hi={hiL2}.");
        });

        run("SR02-3: PromptCompaction BuildCompactSettlementBuildMenu clips at 5/4/3/3 on Legacy80K and exposes full catalog under HighCapacity1M70", () =>
        {
            var view = BuildBaseView();
            var city = new SettlementCompleteState
            {
                SettlementGuid = 5001UL,
                Name = "Testopolis",
                Status = "City",
                AvailableConstructions = new List<AvailableConstructionDto>()
            };
            for (int i = 1; i <= 10; i++)
            {
                city.AvailableConstructions.Add(new AvailableConstructionDto
                {
                    DefinitionName = $"Extension_Test_{i:D2}",
                    Category = "District",
                    IsAvailable = true,
                    IsPositionable = true,
                    ProductionCostExact = 100m
                });
            }
            for (int i = 1; i <= 8; i++)
            {
                city.AvailableConstructions.Add(new AvailableConstructionDto
                {
                    DefinitionName = $"Infrastructure_Test_{i:D2}",
                    Category = "Infrastructure",
                    IsAvailable = true,
                    IsPositionable = false,
                    ProductionCostExact = 80m
                });
            }
            for (int i = 1; i <= 6; i++)
            {
                city.AvailableConstructions.Add(new AvailableConstructionDto
                {
                    DefinitionName = $"Unit_Test_{i:D2}",
                    Category = "Unit",
                    IsAvailable = true,
                    IsPositionable = false,
                    ProductionCostExact = 60m
                });
            }
            for (int i = 1; i <= 6; i++)
            {
                city.AvailableConstructions.Add(new AvailableConstructionDto
                {
                    DefinitionName = $"Project_Test_{i:D2}",
                    Category = "PublicCeremony",
                    IsAvailable = true,
                    IsPositionable = false,
                    ProductionCostExact = 90m
                });
            }

            var mi = typeof(TurnPromptAssembler).GetMethod(
                "BuildCompactSettlementBuildMenuForPolicy",
                BindingFlags.NonPublic | BindingFlags.Static,
                null,
                new[] { typeof(SettlementCompleteState), typeof(EmpireCompleteHumanView), typeof(PromptBudgetPolicy) },
                null);
            Assert(mi != null, "Missing BuildCompactSettlementBuildMenuForPolicy helper.");

            string legMenu = (string)mi!.Invoke(null, new object[] { city, view, PromptBudgetPolicy.Legacy80K })!;
            string hiMenu = (string)mi.Invoke(null, new object[] { city, view, PromptBudgetPolicy.HighCapacity1M70 })!;
            Assert(legMenu.Contains("+5 more", StringComparison.Ordinal) &&
                   legMenu.Contains("+4 more", StringComparison.Ordinal) &&
                   legMenu.Contains("+3 more", StringComparison.Ordinal),
                $"Legacy80K BuildCompactSettlementBuildMenu must clip at 5/4/3/3:\n{legMenu}");
            Assert(!hiMenu.Contains(" more", StringComparison.Ordinal) &&
                   hiMenu.Contains("Extension_Test_10", StringComparison.Ordinal) &&
                   hiMenu.Contains("Infrastructure_Test_08", StringComparison.Ordinal) &&
                   hiMenu.Contains("Unit_Test_06", StringComparison.Ordinal) &&
                   hiMenu.Contains("Project_Test_06", StringComparison.Ordinal),
                $"HighCapacity1M70 BuildCompactSettlementBuildMenu must expose all items without clipping:\n{hiMenu}");
        });

        run("SR02-4: DynamicActionSchemaPersonalizer removes fixed .Take(12)/.Take(16) caps in Minor and Congress schemas", () =>
        {
            var view = BuildBaseView();
            view.Diplomacy = new DiplomacyCompleteState
            {
                ExpansionActive = true,
                KnownMinorFactions = new List<MinorFactionRelationDto>
                {
                    new MinorFactionRelationDto
                    {
                        MinorEmpireIndex = 10,
                        Status = "Patronized",
                        EnactTreatyFailures = Enumerable.Range(1, 15).Select(i => $"Treaty_{i:D2}=None").ToList()
                    }
                },
                InternationalCongress = new InternationalVoteStateDto
                {
                    SnapshotKnown = true,
                    ViewerEmpireIndex = 0,
                    IsCivicVoteUnlocked = true,
                    AnyActiveCivicVote = false,
                    NextSessionLeaderEmpireIndex = 0,
                    NextSessionTurnBegin = 10,
                    ActiveCrisisVotesCount = 0,
                    NumberOfProposableCivics = 0,
                    Options = Enumerable.Range(1, 15).Select(i => new CongressOptionDto
                    {
                        ViewerEmpireIndex = 0,
                        Action = "start_civic_vote",
                        Definition = $"Civics_Test_{i:D2}",
                        Flags = "None"
                    }).ToList()
                }
            };

            var minorParams = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["op"] = new JsonObject { ["type"] = "string" },
                    ["minorId"] = new JsonObject { ["type"] = "integer" },
                    ["treaty"] = new JsonObject { ["type"] = "string" }
                }
            };
            DynamicActionSchemaPersonalizer.Enrich("minor_action", minorParams, view);
            string treatyDesc = minorParams["properties"]!["treaty"]!["description"]!.GetValue<string>();
            Assert(treatyDesc.Contains("Treaty_01", StringComparison.Ordinal) &&
                   treatyDesc.Contains("Treaty_15", StringComparison.Ordinal),
                $"EnrichMinorAction must list all 15 ready treaties without .Take(12): {treatyDesc}");

            var congressParams = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["op"] = new JsonObject { ["type"] = "string" },
                    ["civic"] = new JsonObject { ["type"] = "string" }
                }
            };
            DynamicActionSchemaPersonalizer.Enrich("congress_action", congressParams, view);
            string civicDesc = congressParams["properties"]!["civic"]!["description"]!.GetValue<string>();
            Assert(civicDesc.Contains("Civics_Test_01", StringComparison.Ordinal) &&
                   civicDesc.Contains("Civics_Test_15", StringComparison.Ordinal),
                $"EnrichCongressAction must list all 15 proposable civics without .Take(12): {civicDesc}");

            string root = FindRepoRoot();
            string daspSrc = File.ReadAllText(
                Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.cs"),
                Encoding.UTF8);
            Assert(!daspSrc.Contains(".Take(12)", StringComparison.Ordinal) &&
                   !daspSrc.Contains(".Take(16)", StringComparison.Ordinal),
                "DynamicActionSchemaPersonalizer.cs must not retain fixed .Take(12)/.Take(16) schema caps.");
        });

        run("SR02-5: ActionAvailabilityHelpers scales reason shortening at HighCapacity while keeping 72 chars at legacy 600", () =>
        {
            string longReason = "BlockedByNativeValidator_" + new string('R', 115);
            var excluded = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["claim_wonder"] = longReason
            };
            string legSummary = ActionAvailabilityEvaluator.FormatToolAvailabilitySummary(excluded, view: null, maxEntries: 6, maxChars: 600);
            string hiSummary = ActionAvailabilityEvaluator.FormatToolAvailabilitySummary(excluded, view: null, maxEntries: 64, maxChars: 6_000);

            Assert(!legSummary.Contains(longReason, StringComparison.Ordinal) &&
                   legSummary.Contains("\u2026", StringComparison.Ordinal),
                $"Legacy 600-char summary must keep 72-char reason shortening: {legSummary}");
            Assert(hiSummary.Contains(longReason, StringComparison.Ordinal),
                $"HighCapacity 6000-char summary must preserve 140-char reason verbatim: {hiSummary}");
        });

        run("SR02-6: Prompt section HighCapacity wiring invariants, line caps, and strict cleanliness", () =>
        {
            string root = FindRepoRoot();
            var caps = new (string Path, int MaxLines)[]
            {
                ("src/HumankindArena.CliHost/EmpireStrategicMemoryStore.cs", 980),
                ("src/HumankindArena.CliHost/Prompts/PromptMemoryRenderer.cs", 980),
                ("src/HumankindArena.CliHost/Prompts/PromptBudget.Policy.cs", 980),
                ("src/HumankindArena.CliHost/Prompts/PromptCompaction.cs", 980),
                ("src/HumankindArena.CliHost/Prompts/TurnPromptAssembler.Policy.cs", 980),
                ("src/HumankindArena.CliHost/Prompts/TurnPromptAssembler.cs", 970),
                ("src/HumankindArena.CliHost/Prompts/Sections/CoreAndEconomyPromptSection.cs", 970),
                ("src/HumankindArena.CliHost/Prompts/Sections/SettlementPromptSection.cs", 980),
                ("src/HumankindArena.CliHost/Prompts/Sections/MilitaryAndDiplomacyPromptSection.cs", 970),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.cs", 970),
                ("src/HumankindArena.CliHost/ActionAvailabilityHelpers.cs", 940),
                ("src/HumankindArena.Orchestrator/Tests/SR02PromptSchemaTests.cs", 1_000)
            };
            foreach (var (rel, maxLines) in caps)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                string text = File.ReadAllText(full, Encoding.UTF8);
                int count = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(count > 0 && count <= maxLines, $"{rel} has {count} lines (cap {maxLines}).");
            }

            string tpaPolicy = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Prompts/TurnPromptAssembler.Policy.cs"), Encoding.UTF8);
            string coreSec = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Prompts/Sections/CoreAndEconomyPromptSection.cs"), Encoding.UTF8);
            string settSec = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Prompts/Sections/SettlementPromptSection.cs"), Encoding.UTF8);
            string milSec = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Prompts/Sections/MilitaryAndDiplomacyPromptSection.cs"), Encoding.UTF8);
            string tpa = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Prompts/TurnPromptAssembler.cs"), Encoding.UTF8);

            Assert(tpaPolicy.Contains("highCapacity: effectivePolicy.IsHighCapacity", StringComparison.Ordinal),
                "TurnPromptAssembler.Policy.cs must wire HighCapacity into Layer 3 DiplomaticMailbox.");
            Assert(tpa.Contains("policy!.ResolveL2SubSectionCaps(level)", StringComparison.Ordinal) &&
                   tpa.Contains("policy!.ResolveL29CombinedCap(level)", StringComparison.Ordinal),
                "TurnPromptAssembler.cs must use policy-scaled L2 and L2.9 caps.");
            Assert(coreSec.Contains("AffinityChoicePanel.OverviewForPolicy(", StringComparison.Ordinal) &&
                   coreSec.Contains("TreasuryReading.FormatTopMilitaryUpkeepRollup(view, maxEntries: null, highCapacity: true)", StringComparison.Ordinal),
                "CoreAndEconomyPromptSection.cs must wire AffinityChoicePanel.OverviewForPolicy and TreasuryReading HighCapacity.");
            Assert(settSec.Contains("FormatCitySelectableBuildMenu(s, view, maxCandidatesPerDistrict: null, categoryFilter: null, compactMode: false, pageNumber: 0, highCapacity: true, pageSize: null)", StringComparison.Ordinal) &&
                   settSec.Contains("FormatCityCompactBuildSummary(s, view, highCapacity: true", StringComparison.Ordinal) &&
                   settSec.Contains("BuildCompactSettlementBuildMenuForPolicy(s, view, effectivePolicy)", StringComparison.Ordinal),
                "SettlementPromptSection.cs must wire HighCapacity into city build menu formatters.");
            Assert(milSec.Contains("ResolveMaxForeignUnitsShown(", StringComparison.Ordinal) &&
                   milSec.Contains("ResolveTradeOfferSummaryLimits(", StringComparison.Ordinal) &&
                   milSec.Contains("ResolveMaxMinorFactionsShown(", StringComparison.Ordinal),
                "MilitaryAndDiplomacyPromptSection.cs must wire SR-02 HighCapacity resolvers.");
        });
    }

    private static EmpireCompleteHumanView BuildBaseView() => new EmpireCompleteHumanView
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 0,
            Turn = 202,
            NumberOfMajorEmpires = 4,
            KnownFameStandings = new List<FameStandingDto> { new FameStandingDto { EmpireIndex = 0 } }
        },
        EraAndCulture = new EraAndCultureState { CurrentEraIndex = 5 },
        Diplomacy = new DiplomacyCompleteState(),
        Technology = new TechnologyCompleteState(),
        Economy = new EconomyAndResourcesState(),
        Military = new MilitaryCompleteState(),
        Settlements = new List<SettlementCompleteState>()
    };

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
