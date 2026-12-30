using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-16 tests covering:
/// - Opt-in dynamic profile budget wiring (UseDynamicProfileBudget = false default preserves legacy
///   570K/1.25M behavior; true unlocks 700K/2.8M on qwen4-max, 570,784t on 1214, and 1.4M on 2M/0.70).
/// - End-to-end adopt_religion and upgrade_outpost catalog mounting, description, handler registration,
///   and gating checks.
/// - Hygiene checks across the SR-16 modified/created files.
/// </summary>
public static class SR16PromptSchemaTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR16-1: UseDynamicProfileBudget defaults false and preserves legacy 570K HighCapacity1M70 pins", () =>
        {
            var defaultCfg = new PromptContextBudgetConfig();
            Assert(!defaultCfg.UseDynamicProfileBudget,
                "PromptContextBudgetConfig.UseDynamicProfileBudget must default to false.");
            Assert(defaultCfg.EffectiveInputTokenBudget == PromptBudgetPolicy.MaxSafeHighCapacityInputTokens &&
                   defaultCfg.EffectiveInputCharBudget <= PromptContextBudgetConfig.MaxSafeEffectiveInputChars,
                "Default legacy config must keep EffectiveInputTokenBudget == 570,000 and chars <= 1,250,000.");

            var qwen = new LlmEndpointProfile { Model = "qwen4-max", MaxOutputTokens = 262_144 };
            var deepseek = new LlmEndpointProfile { Model = "deepseek-v4.1-flash-1214", MaxOutputTokens = 393_216 };

            var qwenLegacy = EmpireTurnToolSession.ResolvePromptPolicy(defaultCfg, qwen, 36_000);
            var deepLegacy = EmpireTurnToolSession.ResolvePromptPolicy(defaultCfg, deepseek, 36_000);
            Assert(qwenLegacy == PromptBudgetPolicy.HighCapacity1M70 &&
                   qwenLegacy.TargetUserPromptChars == 420_000 &&
                   qwenLegacy.ContinuationHardBudgetChars == 980_000,
                "Default ResolvePromptPolicy on qwen4-max must stay on legacy HighCapacity1M70.");
            Assert(deepLegacy == PromptBudgetPolicy.HighCapacity1M70,
                "Default ResolvePromptPolicy on deepseek-v4.1-flash-1214 must stay on legacy HighCapacity1M70.");
            Assert(PromptBudgetPolicy.ComputeEffectiveInputTokens(1_000_000, 0.70, true, 262_144, 36_000) == 570_000,
                "Legacy ComputeEffectiveInputTokens must remain capped at 570,000.");
        });

        run("SR16-2: UseDynamicProfileBudget=true routes dynamic 700K/570,784/1.4M policies and boundary fallbacks", () =>
        {
            var dynCfg = new PromptContextBudgetConfig { UseDynamicProfileBudget = true };
            var qwen = new LlmEndpointProfile { Model = "qwen4-max", MaxOutputTokens = 262_144 };
            var deepseek = new LlmEndpointProfile { Model = "deepseek-v4.1-flash-1214", MaxOutputTokens = 393_216 };

            Assert(dynCfg.ResolveForProfile(qwen, 36_000) == (700_000, 2_800_000),
                "ResolveForProfile(qwen4-max) must report (700,000, 2,800,000).");

            var qwenTokens = PromptBudgetPolicy.ComputeDynamicEffectiveInputTokens(1_000_000, 0.70, true, 262_144, 36_000);
            var qwenPolicy = EmpireTurnToolSession.ResolvePromptPolicy(dynCfg, qwen, 36_000);
            Assert(qwenTokens == 700_000 &&
                   qwenPolicy.IsHighCapacity &&
                   qwenPolicy.TargetUserPromptChars == 515_789 &&
                   qwenPolicy.SoftBudgetChars == 491_228 &&
                   qwenPolicy.ContinuationHardBudgetChars == 1_203_509 &&
                   qwenPolicy.TargetUserPromptChars + qwenPolicy.ContinuationHardBudgetChars <= 1_750_000 &&
                   qwenPolicy.TargetUserPromptChars + qwenPolicy.ContinuationHardBudgetChars <= 2_800_000,
                $"Unexpected qwen dynamic policy: tokens={qwenTokens}, target={qwenPolicy.TargetUserPromptChars}, soft={qwenPolicy.SoftBudgetChars}, contHard={qwenPolicy.ContinuationHardBudgetChars}.");

            var deepTokens = PromptBudgetPolicy.ComputeDynamicEffectiveInputTokens(1_000_000, 0.70, true, 393_216, 36_000);
            var deepPolicy = EmpireTurnToolSession.ResolvePromptPolicy(dynCfg, deepseek, 36_000);
            Assert(deepTokens == 570_784 &&
                   deepTokens > PromptBudgetPolicy.MaxSafeHighCapacityInputTokens &&
                   deepPolicy.IsHighCapacity &&
                   deepPolicy.TargetUserPromptChars == 420_578 &&
                   deepPolicy.ContinuationHardBudgetChars == 981_348,
                $"Unexpected 1214 dynamic policy: tokens={deepTokens}, target={deepPolicy.TargetUserPromptChars}, contHard={deepPolicy.ContinuationHardBudgetChars}.");

            var twoMCfg = new PromptContextBudgetConfig { ContextWindowTokens = 2_000_000, UseDynamicProfileBudget = true };
            var twoMTokens = PromptBudgetPolicy.ComputeDynamicEffectiveInputTokens(2_000_000, 0.70, true, 262_144, 36_000);
            var twoMPolicy = EmpireTurnToolSession.ResolvePromptPolicy(twoMCfg, qwen, 36_000);
            Assert(twoMTokens == 1_400_000 &&
                   twoMPolicy.TargetUserPromptChars == 1_031_579 &&
                   twoMPolicy.ContinuationHardBudgetChars == 2_407_018,
                $"Unexpected 2M dynamic policy: tokens={twoMTokens}, target={twoMPolicy.TargetUserPromptChars}, contHard={twoMPolicy.ContinuationHardBudgetChars}.");

            // Schema overhead above reserve trims qwen dynamically from 700,000 -> 697,856.
            var trimmedTokens = PromptBudgetPolicy.ComputeDynamicEffectiveInputTokens(1_000_000, 0.70, true, 262_144, 40_000);
            var trimmedPolicy = EmpireTurnToolSession.ResolvePromptPolicy(dynCfg, qwen, 40_000);
            Assert(trimmedTokens == 697_856 && trimmedPolicy.TargetUserPromptChars < qwenPolicy.TargetUserPromptChars,
                $"Expected dynamic schema trim to 697,856 tokens, got {trimmedTokens}.");

            // Zero MaxOutputTokens falls back to configured OutputReserveTokens (393,216) instead of 0.
            var zeroOutPolicy = EmpireTurnToolSession.ResolvePromptPolicy(dynCfg, new LlmEndpointProfile { MaxOutputTokens = 0 }, 36_000);
            Assert(zeroOutPolicy == deepPolicy,
                "Dynamic profile budget with MaxOutputTokens == 0 must fall back to cb.OutputReserveTokens.");

            // Exact 570,000 boundary returns HighCapacity1M70; mid-range delegates to FromContextWindow.
            Assert(PromptBudgetPolicy.FromDynamicProfileBudget(1_000_000, 0.70, true, 394_000, 36_000) == PromptBudgetPolicy.HighCapacity1M70,
                "Exact 570,000 dynamic tokens must return HighCapacity1M70.");
            var midDyn = PromptBudgetPolicy.FromDynamicProfileBudget(1_000_000, 0.40, true, 262_144, 36_000);
            var midLeg = PromptBudgetPolicy.FromContextWindow(1_000_000, 0.40, true, 262_144, 36_000);
            Assert(midDyn == midLeg && midDyn.IsHighCapacity && midDyn.TargetUserPromptChars < PromptBudgetPolicy.HighCapacity1M70.TargetUserPromptChars,
                "Mid-range dynamic tokens (32K < t < 570K) must match FromContextWindow.");

            // Disabled, zero window, and tiny window all fall back to Legacy80K.
            Assert(PromptBudgetPolicy.FromDynamicProfileBudget(1_000_000, 0.70, false, 262_144, 36_000) == PromptBudgetPolicy.Legacy80K &&
                   PromptBudgetPolicy.FromDynamicProfileBudget(0, 0.70, true, 262_144, 36_000) == PromptBudgetPolicy.Legacy80K &&
                   PromptBudgetPolicy.FromDynamicProfileBudget(100_000, 0.70, true, 262_144, 36_000) == PromptBudgetPolicy.Legacy80K,
                "Disabled, zero-window, and <=32K-token dynamic configs must return Legacy80K.");
            Assert(EmpireTurnToolSession.ResolvePromptPolicy(new PromptContextBudgetConfig { EnableHighCapacityPromptBudget = false, UseDynamicProfileBudget = true }, qwen, 36_000) == PromptBudgetPolicy.Legacy80K &&
                   EmpireTurnToolSession.ResolvePromptPolicy(new PromptContextBudgetConfig { ContextWindowTokens = 0, UseDynamicProfileBudget = true }, qwen, 36_000) == PromptBudgetPolicy.Legacy80K,
                "ResolvePromptPolicy must return Legacy80K when disabled or ContextWindowTokens == 0 even with UseDynamicProfileBudget=true.");
        });

        run("SR16-3: adopt_religion and upgrade_outpost are cataloged, handled, mounted when eligible, and unmounted when ineligible", () =>
        {
            var handler = new SimulationOrderToolHandler();
            Assert(handler.HandledTools.Contains("adopt_religion", StringComparer.Ordinal) &&
                   handler.HandledTools.Contains("upgrade_outpost", StringComparer.Ordinal),
                "SimulationOrderToolHandler must handle adopt_religion and upgrade_outpost.");
            Assert(TurnToolCatalog.TryGetSpec("adopt_religion", out var adoptSpec) &&
                   !adoptSpec.IsFixedPanelTool &&
                   adoptSpec.ShortDescription.Contains("religionId", StringComparison.Ordinal),
                "adopt_religion must be a dynamic catalog tool describing religionId.");
            Assert(TurnToolCatalog.TryGetSpec("upgrade_outpost", out var upgradeSpec) &&
                   !upgradeSpec.IsFixedPanelTool &&
                   upgradeSpec.ShortDescription.Contains("Outpost to City", StringComparison.Ordinal),
                "upgrade_outpost must be a dynamic catalog tool describing Outpost to City evolution.");

            var emptyConsumed = new HashSet<string>(StringComparer.Ordinal);
            var readyView = BuildBaseView();
            readyView.Religion = new ReligionCompleteState
            {
                StateReligionIndex = 0,
                IsAtheist = false,
                IsSecular = false,
                KnownReligions = new List<ReligionSummaryDto>
                {
                    new() { ReligionIndex = 1, Name = "FaithOne", CanConvertTo = true, ConversionKnown = true }
                }
            };
            readyView.Economy = new EconomyAndResourcesState { InfluenceStockExact = 100m };
            readyView.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 42UL, Name = "Camp42", Status = "Camp",
                EvolveCityAction = new SettlementActionDto { ActionName = "EvolveCity", IsAvailable = true, CostExact = 50m }
            });

            Assert(LiveSocietyReadout.CanAdopt(readyView, readyView.Religion.KnownReligions[0]),
                "LiveSocietyReadout.CanAdopt must accept eligible foreign faith.");
            Assert(ExpansionQuote.CanEvolve(readyView, readyView.Settlements[0]),
                "ExpansionQuote.CanEvolve must accept affordable available Camp evolution.");

            var readyPal = TurnToolCatalog.EvaluateDynamicPalette(readyView, emptyConsumed);
            Assert(readyPal.ActiveToolNames.Contains("adopt_religion") &&
                   readyPal.ActiveToolNames.Contains("upgrade_outpost"),
                "Eligible view must mount both adopt_religion and upgrade_outpost.");

            // Ineligible: conversion unknown / atheist lock and insufficient influence.
            var lockedView = BuildBaseView();
            lockedView.Religion = new ReligionCompleteState
            {
                StateReligionIndex = 0,
                IsAtheist = true,
                KnownReligions = new List<ReligionSummaryDto>
                {
                    new() { ReligionIndex = 1, Name = "FaithOne", CanConvertTo = true, ConversionKnown = true }
                }
            };
            lockedView.Economy = new EconomyAndResourcesState { InfluenceStockExact = 49m };
            lockedView.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 42UL, Name = "Camp42", Status = "Camp",
                EvolveCityAction = new SettlementActionDto { ActionName = "EvolveCity", IsAvailable = true, CostExact = 50m }
            });
            var lockedPal = TurnToolCatalog.EvaluateDynamicPalette(lockedView, emptyConsumed);
            Assert(!lockedPal.ActiveToolNames.Contains("adopt_religion") &&
                   lockedPal.ExcludedToolsWithReason.TryGetValue("adopt_religion", out var adoptReason) &&
                   adoptReason == "NoConvertibleForeignReligion",
                "Atheist lock must unmount adopt_religion with NoConvertibleForeignReligion.");
            Assert(!lockedPal.ActiveToolNames.Contains("upgrade_outpost") &&
                   lockedPal.ExcludedToolsWithReason.TryGetValue("upgrade_outpost", out var upgradeReason) &&
                   upgradeReason == "NoAffordableEvolvableOutpost",
                "Insufficient Influence must unmount upgrade_outpost with NoAffordableEvolvableOutpost.");

            // ConversionKnown == false on bridge >= 0.6.17 must also unmount adopt_religion.
            var unknownConvView = BuildBaseView();
            unknownConvView.Religion = new ReligionCompleteState
            {
                StateReligionIndex = 0,
                IsAtheist = false,
                IsSecular = false,
                KnownReligions = new List<ReligionSummaryDto>
                {
                    new() { ReligionIndex = 1, Name = "FaithOne", CanConvertTo = true, ConversionKnown = false }
                }
            };
            var unknownPal = TurnToolCatalog.EvaluateDynamicPalette(unknownConvView, emptyConsumed);
            Assert(!unknownPal.ActiveToolNames.Contains("adopt_religion"),
                "ConversionKnown == false on bridge 0.6.20 must fail closed and unmount adopt_religion.");
        });

        run("SR16-4: SR-16 files satisfy LF, no-BOM, line-cap, and strict purity gates", () =>
        {
            string root = FindRepoRoot();
            var targets = new (string Rel, int MaxLines)[]
            {
                ("src/HumankindArena.Orchestrator/OrchestratorConfig.cs", 970),
                ("src/HumankindArena.CliHost/Prompts/PromptBudget.Policy.cs", 970),
                ("src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs", 970),
                ("src/HumankindArena.Orchestrator/Tests/SR16PromptSchemaTests.cs", 1000)
            };
            string[] forbidden =
            {
                "?" + "? 0",
                "= " + "-1",
                "?" + "? int.MaxValue",
                "catch" + " { }",
                "catch" + " {}",
                "GetValue" + "OrDefault("
            };
            foreach (var (rel, maxLines) in targets)
            {
                string full = Path.Combine(root, rel);
                byte[] raw = File.ReadAllBytes(full);
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                Assert(!text.Contains('\r'), $"{rel} must use pure LF line endings.");
                int lineCount = text.Split('\n').Length - (text.EndsWith('\n') ? 1 : 0);
                Assert(lineCount <= maxLines, $"{rel} exceeds line cap ({lineCount} > {maxLines}).");
                foreach (string bad in forbidden)
                    Assert(!text.Contains(bad, StringComparison.Ordinal), $"{rel} contains forbidden pattern '{bad}'.");
            }
            string sessionSrc = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/EmpireTurnToolSession.cs"), Encoding.UTF8);
            Assert(sessionSrc.Contains("ResolvePromptPolicy(cb, profile, initialSchemaTokens)", StringComparison.Ordinal),
                "EmpireTurnToolSession.cs must preserve SR05-1 call-site pin.");
        });
    }

    private static EmpireCompleteHumanView BuildBaseView() => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 0, Turn = 296, SandboxFrame = 18,
            WorldWidth = 20, WorldHeight = 10, IsAlive = true,
            LoadId = "sr16-load", BridgeVersion = "0.6.20", NumberOfMajorEmpires = 4
        },
        EraAndCulture = new EraAndCultureState { CurrentEraIndex = 5, CurrentFactionName = "TestFaction" },
        Economy = new EconomyAndResourcesState(),
        Military = new MilitaryCompleteState(),
        Diplomacy = new DiplomacyCompleteState(),
        Technology = new TechnologyCompleteState(),
        CultureAndCivics = new CultureAndCivicsState(),
        Religion = new ReligionCompleteState(),
        WondersAndProjects = new WondersAndProjectsState(),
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
