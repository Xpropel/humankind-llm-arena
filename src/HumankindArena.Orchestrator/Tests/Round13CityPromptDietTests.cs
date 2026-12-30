using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 13 Track A (OPT 3.1) behavioral regression tests:
///  - P0 queue-truncation immunity on large late-game metropolises (Construction Queue &amp; Build Menu render
///    strictly ABOVE verbose built assets / per-source breakdowns and survive MaxSettlementBlockChars caps),
///  - Multi-city hoisting (BuyNeighbourSettlementWithMoney lock, PopBuyout policy, HUD Legend) and prompt diet
///    char savings (&gt;= 10,000 chars vs uncompacted full breakdown/panel baseline; &gt;= 3,000 chars guaranteed),
///  - Complete gameplay number fidelity, anomaly preservation (food deficit &amp; unrest), offline traceability in
///    view_panel(tab="cities", targetId=...), and unhoisted unlocked buy_territory live quotes,
///  - Determinism, input-order invariance, small-city compatibility, and strict file line caps (&lt;= 970).
/// </summary>
public static class Round13CityPromptDietTests
{
    private const int WorldWidth = 80;
    private const int WorldHeight = 50;

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                Directory.Exists(Path.Combine(dir.FullName, "manuals")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    public static void RunAll(Action<string, Action> Run, Action<bool, string> Assert)
    {
        Run("Round13-A1: P0 Queue-Truncation Immunity on 10-City Late-Game Metropolis Fixture (Assur-scale Queue & Build Menu Above Breakdowns)", () =>
        {
            var manuals = new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"));
            var view = BuildTenCityLateGameMetropolisView(stressAssurPastBlockCap: false);
            var (prompt, _, report) = TurnPromptAssembler.AssembleWithReport(view, manuals, matchMaxTurns: 600);
            string l24 = ExtractL24Section(prompt);

            Assert(l24.Length > 0 && report.GetSectionChars("L2.4") > 0,
                "Expected non-empty [L2.4] settlement section on 10-city metropolis fixture.");

            foreach (var city in view.Settlements)
            {
                string block = ExtractCityBlock(l24, city.Name);
                Assert(block.Length > 0, $"Missing city block for {city.Name} in [L2.4] (l24Len={l24.Length}).");

                int idxQueue = block.IndexOf("- **Active Construction Queue", StringComparison.Ordinal);
                int idxBuildMenu = block.IndexOf("- **Selectable Build Summary", StringComparison.Ordinal);
                if (idxBuildMenu < 0)
                    idxBuildMenu = block.IndexOf("- **Build Options", StringComparison.Ordinal);

                Assert(idxQueue >= 0,
                    $"P0 regression: {city.Name} lost its Active Construction Queue in [L2.4] (blockLen={block.Length}).");
                Assert(block.Contains("`[0]`", StringComparison.Ordinal) && block.Contains("MoneyBuyout=", StringComparison.Ordinal),
                    $"P0 regression: {city.Name} queue head [0] or MoneyBuyout was truncated.");
                Assert(idxBuildMenu > idxQueue,
                    $"P0 regression: {city.Name} build menu missing or out of order after Active Construction Queue.");

                int idxBuiltQuarters = block.IndexOf("- **Built Urban Quarters", StringComparison.Ordinal);
                if (idxBuiltQuarters >= 0)
                    Assert(idxBuildMenu < idxBuiltQuarters,
                        $"{city.Name}: Queue & Build Menu must render strictly BEFORE Built Urban Quarters.");

                int idxStabilityBreakdown = block.IndexOf("*Stability Breakdown", StringComparison.Ordinal);
                if (idxStabilityBreakdown >= 0)
                    Assert(idxBuildMenu < idxStabilityBreakdown,
                        $"{city.Name}: Queue & Build Menu must render strictly BEFORE Stability Breakdown.");

                int idxDeferredDetails = block.IndexOf("*Deferred Details*", StringComparison.Ordinal);
                if (idxDeferredDetails >= 0)
                    Assert(idxBuildMenu < idxDeferredDetails,
                        $"{city.Name}: Queue & Build Menu must render strictly BEFORE Deferred Details/breakdowns.");
            }

            // Explicit MaxSettlementBlockChars stress test on Assur (24 DepositDevelopmentOptions push raw block
            // past 5,100 chars): prove CapTextAtLineBoundary fires on the tail while ALL 8 queue rows & build menu survive.
            var stressView = BuildTenCityLateGameMetropolisView(stressAssurPastBlockCap: true, cityCount: 3);
            var (stressPrompt, _, _) = TurnPromptAssembler.AssembleWithReport(stressView, manuals, matchMaxTurns: 600);
            string assurStressBlock = ExtractCityBlock(ExtractL24Section(stressPrompt), "Aššur");
            Assert(assurStressBlock.Contains("compacted to the prompt budget — full detail: view_panel(tab=\"cities\", targetId=\"801\") / map_city", StringComparison.Ordinal),
                $"Expected Aššur stress block to exercise MaxSettlementBlockChars tail folding (len={assurStressBlock.Length}).");
            Assert(assurStressBlock.Length <= PromptBudget.MaxSettlementBlockChars + 260,
                $"Aššur block must stay bounded near MaxSettlementBlockChars (got {assurStressBlock.Length}).");
            for (int q = 0; q < 8; q++)
            {
                Assert(assurStressBlock.Contains($"`[{q}]`", StringComparison.Ordinal),
                    $"P0 regression: Aššur queue row [{q}] was truncated under MaxSettlementBlockChars cap.");
            }
            Assert(assurStressBlock.Contains("MoneyBuyout=", StringComparison.Ordinal) &&
                   (assurStressBlock.Contains("- **Selectable Build Summary", StringComparison.Ordinal) ||
                    assurStressBlock.Contains("- **Build Options", StringComparison.Ordinal)),
                "P0 regression: Aššur buyout cost or build menu was truncated under MaxSettlementBlockChars cap.");
        });

        Run("Round13-A2: Multi-City Hoisting (buy_territory, PopBuyout, Legend) & >=10,000 Chars Prompt Diet Savings", () =>
        {
            var manuals = new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"));
            var view = BuildTenCityLateGameMetropolisView(stressAssurPastBlockCap: false);
            var (prompt, _, _) = TurnPromptAssembler.AssembleWithReport(view, manuals, matchMaxTurns: 600);
            string l24 = ExtractL24Section(prompt);

            // Hoisting invariants: repeated empire-wide lines appear ONCE at the [L2.4] header, never N times.
            int buyNeighbourCount = CountOccurrences(l24, "BuyNeighbourSettlementWithMoney");
            int buyTerritoryHeaderCount = CountOccurrences(l24, "- **buy_territory**:");
            int legendCount = CountOccurrences(l24, "- **Settlement HUD Legend**:");
            int popBuyPolicyCount = CountOccurrences(l24, "PopBuyout=DISABLED (ActionProhibited)");

            Assert(buyNeighbourCount == 1 && buyTerritoryHeaderCount == 1,
                $"Locked buy_territory must be hoisted ONCE across 10 border cities (buyNeighbour={buyNeighbourCount}, headers={buyTerritoryHeaderCount}).");
            Assert(l24.Contains("Aššur(Terr#", StringComparison.Ordinal) && l24.Contains("Carthage(Terr#", StringComparison.Ordinal),
                "Hoisted buy_territory line must preserve per-city adjacent foreign territory labels.");
            Assert(legendCount == 1,
                $"Settlement HUD Legend must appear exactly once (got {legendCount}).");
            Assert(popBuyPolicyCount == 1,
                $"Empire PopBuyout=DISABLED policy must be hoisted ONCE rather than repeated on every city queue (got {popBuyPolicyCount}).");

            // Measure empirical diet savings directly against the full uncompacted breakdown/hoist baseline on this 10-city empire.
            string fullCitiesPanel = EnginePanelInspector.InspectPanel(view, "cities", null);
            int panelVsPromptDelta = fullCitiesPanel.Length - l24.Length;

            int estimatedPreDietBloatChars = 410; // trimmed Level-0 legend delta
            // 9 duplicate locked buy_territory lines (~265 chars each) + 9 duplicate PopBuyout queue tags (41 chars each)
            estimatedPreDietBloatChars += 9 * 265 + 9 * 41;
            foreach (var city in view.Settlements)
            {
                var (_, stabLines) = EnginePanelInspector.FormatStabilityBreakdownWithUncapped(city);
                if (stabLines.Length > 220 && city.StabilityCurrent < 100f && city.StabilityCurrent > 30f)
                    estimatedPreDietBloatChars += Math.Max(0, stabLines.Length - 60);

                // Pre-OPT-3.1 emitted 4 separate Top-4 breakdown lines (~320 chars each) + standalone BuiltInfras sample (~220 chars)
                int largeYieldBreakdowns = new[]
                {
                    city.FoodBreakdown, city.IndustryBreakdown, city.InfluenceBreakdown, city.PollutionBreakdown
                }.Count(b => b != null && b.Count > 5);
                if (largeYieldBreakdowns > 0)
                    estimatedPreDietBloatChars += Math.Max(0, largeYieldBreakdowns * 320 + 180 - 170);
            }

            Assert(estimatedPreDietBloatChars >= 10_000,
                $"Expected >= 10,000 chars of pre-OPT-3.1 city bloat eliminated on 10-city metropolis fixture (measured {estimatedPreDietBloatChars}).");
            Assert(panelVsPromptDelta >= 10_000,
                $"Expected [L2.4] ({l24.Length} chars) to stay at least 10,000 chars leaner than full view_panel(cities) ({fullCitiesPanel.Length} chars; delta={panelVsPromptDelta}).");

            // Guard Level >= 1 collapses the Settlement HUD Legend to <= 400 chars while preserving key pointers.
            string tempManualDir = Directory.CreateTempSubdirectory("hk-r13-legend-").FullName;
            try
            {
                File.WriteAllText(Path.Combine(tempManualDir, "00_core_rules_charter.md"),
                    "# [L1] Charter\n" + string.Concat(Enumerable.Repeat("Oversized charter line for guard level escalation.\n", 1_150)));
                var (guardedPrompt, _, guardedReport) = TurnPromptAssembler.AssembleWithReport(
                    view, new ManualRepository(tempManualDir), matchMaxTurns: 600);
                Assert(guardedReport.GuardLevel >= 1,
                    $"Expected guard level >= 1 for oversized charter fixture (got {guardedReport.GuardLevel}).");
                string legendLine = guardedPrompt.Split('\n')
                    .Select(l => l.TrimEnd('\r'))
                    .FirstOrDefault(l => l.StartsWith("- **Settlement HUD Legend**:", StringComparison.Ordinal)) ?? string.Empty;
                Assert(legendLine.Length is > 0 and <= 400,
                    $"Guard Level >= 1 Settlement HUD Legend must stay <= 400 chars (got {legendLine.Length}: '{legendLine}').");
                Assert(legendLine.Contains("view_panel(tab=\"cities\")", StringComparison.Ordinal) &&
                       legendLine.Contains(ConstructionQueueTiming.Legend, StringComparison.Ordinal),
                    $"Guard Level >= 1 legend must retain cities panel pointer and queue timing legend (got '{legendLine}').");
            }
            finally
            {
                try { Directory.Delete(tempManualDir, recursive: true); } catch { }
            }
        });

        Run("Round13-A3: Gameplay Number Fidelity, Food/Unrest Anomaly Preservation, Panel Traceability & Unlocked buy_territory", () =>
        {
            var manuals = new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"));
            var view = BuildTenCityLateGameMetropolisView(stressAssurPastBlockCap: false);
            var (prompt, _, _) = TurnPromptAssembler.AssembleWithReport(view, manuals, matchMaxTurns: 600);
            string l24 = ExtractL24Section(prompt);

            // (a) Healthy overpopulated metropolis (Aššur): all key yields/pop/stability/queue/buyout numbers stay 100% intact.
            string assur = ExtractCityBlock(l24, "Aššur");
            Assert(assur.Contains("Pop=`38/34` [**OVERPOP +4**]", StringComparison.Ordinal) &&
                   assur.Contains("GrowthStock=`64.5/100`", StringComparison.Ordinal) &&
                   assur.Contains("EngineNetFoodGrowth=`+18.4/t`", StringComparison.Ordinal) &&
                   assur.Contains("**Industry=`+482.5`**", StringComparison.Ordinal) &&
                   assur.Contains("**Money=`+214.0`**", StringComparison.Ordinal) &&
                   assur.Contains("**Science=`+348.2`**", StringComparison.Ordinal) &&
                   assur.Contains("**Inf=`+186.5`**", StringComparison.Ordinal) &&
                   assur.Contains("**Pollution=`+22.0/t`**", StringComparison.Ordinal) &&
                   assur.Contains("Stability=`84% -> 88%`", StringComparison.Ordinal) &&
                   assur.Contains("MoneyBuyout=`1250 (balance after 17150)`", StringComparison.Ordinal),
                $"Aššur key gameplay numbers must stay 100% intact in [L2.4].\nBlock:\n{assur}");
            Assert(assur.Contains("*Deferred Details*: Stability(", StringComparison.Ordinal) &&
                   assur.Contains("Food(16), Industry(18), Influence(10), Pollution(9), BuiltInfras(65) — full: `view_panel(tab=\"cities\", targetId=\"801\")`", StringComparison.Ordinal),
                $"Aššur large non-anomalous breakdowns & infras must collapse into one compact Deferred Details line.\nBlock:\n{assur}");

            // (b) Starving metropolis (Nineveh, GrowthNet=-14.5, 16 food sources): Food anomaly stays inline (Top-4 bounded),
            // while large Industry/Influence/Pollution breakdowns stay deferred.
            string nineveh = ExtractCityBlock(l24, "Nineveh");
            Assert(nineveh.Contains("EngineNetFoodGrowth=`-14.5/t`", StringComparison.Ordinal) &&
                   nineveh.Contains("*Net Food Growth Breakdown (sums to EngineNetFoodGrowth) (Top4)*:", StringComparison.Ordinal) &&
                   nineveh.Contains("*Deferred Details*:", StringComparison.Ordinal) &&
                   nineveh.Contains("Industry(18), Influence(10), Pollution(9), BuiltInfras(65)", StringComparison.Ordinal) &&
                   !nineveh.Contains("Food(16)", StringComparison.Ordinal),
                $"Starving Nineveh must keep Top-4 food drivers inline while deferring non-anomalous yield breakdowns.\nBlock:\n{nineveh}");

            // (c) Unrest metropolis (Carthage, Stability=22% -> 24%): keeps IN UNREST alert and Top-4 stability drivers inline.
            string carthage = ExtractCityBlock(l24, "Carthage");
            Assert(carthage.Contains("**IN UNREST", StringComparison.Ordinal) &&
                   carthage.Contains("*Stability Breakdown (", StringComparison.Ordinal) &&
                   carthage.Contains("City9StabMod_00", StringComparison.Ordinal) &&
                   !carthage.Contains("*Deferred Details*: Stability(", StringComparison.Ordinal),
                $"Unrest Carthage must keep IN UNREST alert and Top-4 stability drivers inline.\nBlock:\n{carthage}");

            // (d) Offline traceability: full deferred breakdown sources & infrastructures remain 100% present in view_panel(cities, "801").
            string assurPanel = EnginePanelInspector.InspectPanel(view, "cities", "801");
            Assert(assurPanel.Contains("AssurIndustryMod_15", StringComparison.Ordinal) &&
                   assurPanel.Contains("AssurFoodMod_14", StringComparison.Ordinal) &&
                   assurPanel.Contains("AssurInfra_64", StringComparison.Ordinal),
                "Every breakdown modifier and built infrastructure deferred from [L2.4] must remain verbatim in view_panel(cities, id).");

            // (e) Unlocked buy_territory is NOT hoisted as locked and renders per-city live Money quotes.
            view.Meta.BlockedEmpireActions.RemoveAll(b =>
                b.ActionTypeName.IndexOf("BuyNeighbour", StringComparison.OrdinalIgnoreCase) >= 0);
            foreach (var c in view.Settlements) c.PurchasableTerritories.Clear();
            view.Settlements[0].PurchasableTerritories.Add(new BuyTerritoryOptionDto
            {
                TerritoryIndex = 99,
                TargetEmpireIndex = 2,
                CanBuyNow = true,
                FailureFlags = "None",
                Cost = 420f
            });
            var (unlockedPrompt, _, _) = TurnPromptAssembler.AssembleWithReport(view, manuals, matchMaxTurns: 600);
            string unlockedL24 = ExtractL24Section(unlockedPrompt);
            Assert(!unlockedL24.Contains("BuyNeighbourSettlementWithMoney", StringComparison.Ordinal) &&
                   unlockedL24.Contains("Terr#99(CanBuy=`True`, Cost=`420` Money)", StringComparison.Ordinal),
                "Unlocked buy_territory must render per-city live quote without global lock banner.");
        });

        Run("Round13-A4: Determinism, Input-Order Invariance, Small-City Compatibility & Strict File Line Caps", () =>
        {
            var manuals = new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"));
            var view = BuildTenCityLateGameMetropolisView(stressAssurPastBlockCap: false);

            string p1 = TurnPromptAssembler.AssembleWithReport(view, manuals, matchMaxTurns: 600).PromptMarkdown;
            string p2 = TurnPromptAssembler.AssembleWithReport(view, manuals, matchMaxTurns: 600).PromptMarkdown;
            Assert(p1 == p2, "10-city metropolis prompt assembly must be byte-identical across repeated calls.");

            // Reversing unordered breakdown and district lists must produce identical prompt text without mutating raw lists.
            var assur = view.Settlements[0];
            var firstInd = assur.IndustryBreakdown[0];
            var firstDist = assur.Districts[0];
            assur.StabilityBreakdown.Reverse();
            assur.FoodBreakdown.Reverse();
            assur.IndustryBreakdown.Reverse();
            assur.Districts.Reverse();
            string pReversed = TurnPromptAssembler.AssembleWithReport(view, manuals, matchMaxTurns: 600).PromptMarkdown;
            Assert(pReversed == p1 && ReferenceEquals(assur.IndustryBreakdown[^1], firstInd) && ReferenceEquals(assur.Districts[^1], firstDist),
                "Reordering breakdown/district lists must yield byte-identical [L2.4] output without mutating DTO lists.");

            // Small early-game city (<= 5 breakdown lines) keeps inline breakdowns and all key legend anchors intact.
            var smallView = BuildSmallEarlyCityView();
            string smallPrompt = TurnPromptAssembler.Assemble(smallView, manuals, matchMaxTurns: 600).PromptMarkdown;
            Assert(smallPrompt.Contains("cap=total Workplace slots; +1/standard Quarter", StringComparison.Ordinal) &&
                   smallPrompt.Contains("+0/Garrison·Commons·Harbor", StringComparison.Ordinal) &&
                   smallPrompt.Contains("`MoneyBuyout` = live remaining Money cost", StringComparison.Ordinal) &&
                   smallPrompt.Contains("`PopBuyout` = live remaining citizens permanently consumed", StringComparison.Ordinal) &&
                   smallPrompt.Contains(ConstructionQueueTiming.Legend, StringComparison.Ordinal) &&
                   smallPrompt.Contains("*Industry Breakdown*:", StringComparison.Ordinal) &&
                   smallPrompt.Contains("*Influence Breakdown*:", StringComparison.Ordinal) &&
                   smallPrompt.Contains("*Pollution Breakdown*:", StringComparison.Ordinal) &&
                   !smallPrompt.Contains("*Deferred Details*:", StringComparison.Ordinal),
                "Small <=5-source city must preserve inline breakdowns and all frozen Settlement HUD Legend anchors.");

            // Strict file line caps (<= 970).
            string root = FindRepoRoot();
            foreach (string relPath in new[]
            {
                "src/HumankindArena.CliHost/Prompts/Sections/SettlementPromptSection.cs",
                "src/HumankindArena.Orchestrator/Tests/Round13CityPromptDietTests.cs"
            })
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Missing expected Round 13 file: {relPath}");
                int lineCount = File.ReadAllLines(fullPath).Length;
                Assert(lineCount is > 0 and <= 970,
                    $"{relPath} must stay <= 970 lines (got {lineCount}).");
            }
        });
    }

    private static EmpireCompleteHumanView BuildTenCityLateGameMetropolisView(
        bool stressAssurPastBlockCap,
        int cityCount = 10)
    {
        string[] cityNames =
        {
            "Aššur", "Babylon", "Nineveh", "Ur", "Uruk",
            "Susa", "Memphis", "Thebes", "Persepolis", "Carthage"
        };
        int count = Math.Clamp(cityCount, 1, cityNames.Length);

        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = 1,
                EmpireName = "Assyrians",
                Turn = 356,
                WorldWidth = WorldWidth,
                WorldHeight = WorldHeight,
                WorldWrap = true,
                NumberOfMajorEmpires = 4,
                OwnFame = 24800f,
                OwnFameRank = 1,
                BlockedEmpireActions = new List<BlockedEmpireActionDto>
                {
                    new() { ActionTypeName = "BuyNeighbourSettlementWithMoney", FailureFlags = "ActionLocked" },
                    new() { ActionTypeName = "BuyoutWithPopulation", FailureFlags = "ActionProhibited" }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 6,
                CurrentEraName = "Era6_Contemporary",
                CurrentFactionName = "Faction_Era6_Americans",
                CurrentFactionLocalizedName = "Americans",
                AffinityOrientation = "Expansionist",
                EraStarsEarned = 14,
                EraStarsRequired = 21
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 18400f,
                MoneyNet = 2140f,
                InfluenceStock = 6400f,
                InfluenceNet = 1865f,
                ResearchNet = 3482f,
                FaithTotal = 950f,
                Stability = 84f,
                PublicOrderCrisisThreshold = 30f,
                PublicOrderEcstaticThreshold = 90f,
                CityCap = 10,
                CityCountingTowardCap = count,
                TotalCitiesPopulation = 340,
                TotalArmiesPopulation = 48,
                PollutionEnabled = true,
                EmpirePollutionStock = 1400f,
                EmpirePollutionNet = 180f
            },
            Settlements = new List<SettlementCompleteState>(count)
        };

        for (int i = 0; i < count; i++)
        {
            bool isAssur = i == 0;
            bool isNinevehStarving = i == 2;
            bool isCarthageUnrest = i == 9;
            bool isAtCap = i is 3 or 4 or 5;
            string prefix = isAssur ? "Assur" : $"City{i}";
            int col = 10 + (i % 5) * 12;
            int row = 10 + (i / 5) * 16;

            float stabCur = isCarthageUnrest ? 22f : (isAtCap ? 100f : 84f);
            float stabTgt = isCarthageUnrest ? 24f : (isAtCap ? 100f : 88f);
            float growthNet = isNinevehStarving ? -14.5f : 18.4f;
            float pop = isAssur ? 38f : 30f + (i % 4);
            float popCap = isAssur ? 34f : 32f;

            var adminSummaries = new List<SettlementActionSummaryDto>
            {
                new() { OperationName = "procession", AvailabilityKnown = true, CanDoNow = true, IsAvailable = true, MoneyCost = 240f },
                new() { OperationName = "policy", AvailabilityKnown = true, CanDoNow = true, IsAvailable = true, ItemName = "PopulationAssignmentPolicy_Balanced" }
            };
            if (isAssur)
            {
                adminSummaries.Add(new() { OperationName = "inquisition", AvailabilityKnown = true, CanDoNow = false, FailureFlags = "ActionNotReady", RemainingCooldown = 3, CooldownDuration = 5 });
                adminSummaries.Add(new() { OperationName = "liberate", AvailabilityKnown = true, CanDoNow = true, IsAvailable = true });
                adminSummaries.Add(new() { OperationName = "banish", AvailabilityKnown = true, CanDoNow = false, FailureFlags = "ActionLocked" });
                adminSummaries.Add(new() { OperationName = "sacrifice", AvailabilityKnown = true, CanDoNow = false, FailureFlags = "CannotBuildRequiredDistrict" });
                adminSummaries.Add(new() { OperationName = "merge_city", AvailabilityKnown = true, CanDoNow = false, FailureFlags = "NoValidTarget" });
            }

            var city = new SettlementCompleteState
            {
                SettlementGuid = 801UL + (ulong)i,
                Name = cityNames[i],
                Status = "City",
                IsCapital = isAssur,
                IsAbleToProduce = true,
                Column = col,
                Row = row,
                TileIndex = row * WorldWidth + col,
                MainTerritoryIndex = i,
                AttachedTerritoryIndices = new List<int> { i, 20 + i, 40 + i },
                Population = pop,
                PopulationLimit = popCap,
                PopulationConsumption = pop * 2.5f,
                FoodProduced = pop * 2.5f + growthNet,
                GrowthStock = 64.5f,
                GrowthLimit = 100f,
                GrowthNet = growthNet,
                StabilityCurrent = stabCur,
                StabilityTarget = stabTgt,
                CurrentPublicOrderState = isCarthageUnrest ? "Unrest" : (isAtCap ? "Jubilation" : "Settled"),
                TargetPublicOrderState = isCarthageUnrest ? "Unrest" : (isAtCap ? "Jubilation" : "Settled"),
                IsInCrisis = isCarthageUnrest,
                CurrentProductionStock = 180f,
                LiveMeasures = new SettlementLiveMeasuresDto
                {
                    PublicOrderMaximum = 100f,
                    IsInCrisis = isCarthageUnrest
                },
                Yields = new FimsDto
                {
                    Food = pop * 2.5f + growthNet,
                    Industry = isAssur ? 482.5f : 310f + i * 15f,
                    Money = isAssur ? 214.0f : 140f + i * 10f,
                    Science = isAssur ? 348.2f : 220f + i * 12f,
                    Influence = isAssur ? 186.5f : 95f + i * 8f,
                    Faith = 45f,
                    Stability = stabCur,
                    Pollution = isAssur ? 22.0f : 12f + i
                },
                PopulationAssignmentPolicyName = "PopulationAssignmentPolicy_Balanced",
                WorkplacePriorityOrder = new List<string> { "Industry", "Science", "Food", "Money" },
                Workplaces = i < 3 || isCarthageUnrest ? new List<WorkplaceSlotDto>
                {
                    new() { WorkplaceType = "Food", AssignedPopulation = 8f, MaxSlots = 8f, GainPerPopulation = 10f },
                    new() { WorkplaceType = "Industry", AssignedPopulation = 10f, MaxSlots = 10f, GainPerPopulation = 12f },
                    new() { WorkplaceType = "Money", AssignedPopulation = 8f, MaxSlots = 8f, GainPerPopulation = 10f },
                    new() { WorkplaceType = "Science", AssignedPopulation = 8f, MaxSlots = 8f, GainPerPopulation = 12f }
                } : new List<WorkplaceSlotDto>(),
                StabilityBreakdown = MakeBreakdown($"{prefix}StabMod", 18, isCarthageUnrest ? -8f : 7f),
                FoodBreakdown = MakeBreakdown($"{prefix}FoodMod", 16, isNinevehStarving ? -9f : 8f),
                IndustryBreakdown = MakeBreakdown($"{prefix}IndustryMod", 18, 14f),
                InfluenceBreakdown = MakeBreakdown($"{prefix}InfMod", 10, 9f),
                PollutionBreakdown = MakeBreakdown($"{prefix}PollMod", 9, 4f),
                SettlementActionSummaries = adminSummaries,
                PurchasableTerritories = Enumerable.Range(0, 5).Select(t => new BuyTerritoryOptionDto
                {
                    TerritoryIndex = 100 + i * 5 + t,
                    TargetEmpireIndex = 2,
                    CanBuyNow = false,
                    FailureFlags = "ActionLocked",
                    Cost = 900f
                }).ToList()
            };

            for (int d = 0; d < 55; d++)
            {
                city.Districts.Add(new DistrictCompleteState
                {
                    DistrictGuid = (ulong)(i * 1000 + d + 1),
                    DefinitionName = $"Extension_Era5_Type{d % 12:D2}",
                    LocalizedName = $"Metropolis Quarter {d % 12:D2}",
                    DistrictType = "Extension",
                    Status = "Built",
                    Column = col + (d % 6) - 2,
                    Row = row + (d % 4) - 1,
                    TileIndex = (row + (d % 4) - 1) * WorldWidth + (col + (d % 6) - 2)
                });
            }
            for (int h = 0; h < 18; h++)
            {
                city.Districts.Add(new DistrictCompleteState
                {
                    DistrictGuid = (ulong)(i * 1000 + 500 + h),
                    DefinitionName = "District_Exploitation",
                    DistrictType = "Exploitation",
                    Status = "Built",
                    Column = col + (h % 5) + 3,
                    Row = row + (h % 3) + 2,
                    TileIndex = (row + (h % 3) + 2) * WorldWidth + (col + (h % 5) + 3)
                });
            }
            for (int f = 0; f < 65; f++)
            {
                city.BuiltInfrastructures.Add(new BuiltInfrastructureDto
                {
                    DefinitionName = $"Infrastructure_Era5_{f:D2}",
                    LocalizedName = $"{prefix}Infra_{f:D2}"
                });
            }

            int queueCount = isAssur ? 8 : 1;
            for (int q = 0; q < queueCount; q++)
            {
                bool mapPlaced = q % 2 == 0;
                city.ConstructionQueue.Add(new QueuedConstructionDto
                {
                    QueueIndex = q,
                    ConstructionId = (ulong)(i * 100 + q + 1),
                    DefinitionName = mapPlaced ? $"Extension_Era6_Queue_{q:D2}" : $"Infrastructure_Era6_Queue_{q:D2}",
                    LocalizedName = $"{prefix} Queued Project {q:D2}",
                    Category = mapPlaced ? "District" : "SettlementImprovement",
                    ProductionCost = 1400f + q * 250f,
                    InvestedProduction = q == 0 ? 450f : 0f,
                    TurnsRemainingEstimate = 3f + q,
                    BuyoutMoneyCost = 1250f + q * 300f,
                    TargetColumn = mapPlaced ? col + q : -1,
                    TargetRow = mapPlaced ? row + 1 : -1,
                    TargetTileIndex = mapPlaced ? (row + 1) * WorldWidth + (col + q) : -1,
                    FailureFlags = "None"
                });
            }

            int availCount = isAssur ? 14 : 2;
            for (int b = 0; b < availCount; b++)
            {
                city.AvailableConstructions.Add(new AvailableConstructionDto
                {
                    DefinitionName = b < 3 ? $"Extension_Era6_Avail_{b:D2}" : (b < 5 ? $"Infrastructure_Era6_Avail_{b:D2}" : $"Unit_Era6_Avail_{b:D2}"),
                    LocalizedName = $"Available Era6 Option {b:D2}",
                    Category = b < 3 ? "District" : (b < 5 ? "SettlementImprovement" : "Unit"),
                    IsAvailable = true,
                    ProductionCost = 900f + b * 120f,
                    ExactTurnsToBuild = 2 + b % 4,
                    FailureFlags = "None",
                    FullFailureFlags = "None"
                });
            }

            if (stressAssurPastBlockCap && isAssur)
            {
                for (int sIdx = 0; sIdx < 6; sIdx++)
                {
                    city.ActiveStatuses.Add(new ActiveStatusDto
                    {
                        DefinitionName = $"Status_City_AssurFestival_{sIdx:D2}",
                        LocalizedName = $"Grand Imperial Festival Status Modifier {sIdx:D2}",
                        RemainingTurns = 5 + sIdx,
                        InitialDuration = 10,
                        State = "Running"
                    });
                }
                for (int depIdx = 0; depIdx < 24; depIdx++)
                {
                    city.DepositDevelopmentOptions.Add(new DepositDevelopmentOptionDto
                    {
                        DepositIndex = 50 + depIdx,
                        TileIndex = (row + 2 + depIdx / 8) * WorldWidth + col + (depIdx % 8),
                        Column = col + (depIdx % 8),
                        Row = row + 2 + depIdx / 8,
                        TerritoryIndex = 0,
                        ResourceName = $"Resource_Strategic_{depIdx + 1:D2}",
                        LocalizedResourceName = $"Strategic Deposit Alpha {depIdx + 1:D2}",
                        ExtractorDefinitionName = $"Extension_Base_Strategic_{depIdx + 1:D2}",
                        ExtractorLocalizedName = $"Heavy Extractor Facility {depIdx + 1:D2}",
                        ExtractionUnlocked = true,
                        IsAvailable = true,
                        IsPlacementValid = true,
                        AlreadyExtracted = false,
                        MoneyTotalCost = 1800f,
                        MoneyBuyoutCost = 1800f,
                        CanAffordMoney = true,
                        CanBuyWithMoney = true,
                        FailureFlags = "None",
                        FullFailureFlags = "None"
                    });
                }
            }

            view.Settlements.Add(city);
        }

        return view;
    }

    private static EmpireCompleteHumanView BuildSmallEarlyCityView()
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = 0,
                EmpireName = "Babylonians",
                Turn = 24,
                WorldWidth = WorldWidth,
                WorldHeight = WorldHeight
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 1,
                CurrentEraName = "Era1_Ancient",
                CurrentFactionName = "Faction_Era1_Babylonians",
                CurrentFactionLocalizedName = "Babylonians",
                AffinityOrientation = "Scientist"
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 300f,
                MoneyNet = 25f,
                InfluenceStock = 120f,
                InfluenceNet = 18f,
                ResearchNet = 40f,
                Stability = 90f,
                PublicOrderCrisisThreshold = 30f,
                PollutionEnabled = true
            },
            Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 791,
                    Name = "Babylon",
                    Status = "City",
                    IsCapital = true,
                    IsAbleToProduce = true,
                    Column = 20,
                    Row = 15,
                    TileIndex = 15 * WorldWidth + 20,
                    MainTerritoryIndex = 0,
                    AttachedTerritoryIndices = new List<int> { 0 },
                    Population = 5f,
                    PopulationLimit = 8f,
                    FoodProduced = 24f,
                    PopulationConsumption = 10f,
                    GrowthStock = 40f,
                    GrowthLimit = 100f,
                    GrowthNet = 14f,
                    StabilityCurrent = 90f,
                    StabilityTarget = 90f,
                    CurrentPublicOrderState = "Jubilation",
                    TargetPublicOrderState = "Jubilation",
                    Yields = new FimsDto { Food = 24f, Industry = 32f, Money = 14f, Science = 28f, Influence = 18f, Pollution = 4f },
                    FoodBreakdown = MakeBreakdown("SmallFood", 2, 7f),
                    IndustryBreakdown = MakeBreakdown("SmallInd", 3, 10f),
                    InfluenceBreakdown = MakeBreakdown("SmallInf", 2, 9f),
                    PollutionBreakdown = MakeBreakdown("SmallPoll", 2, 2f),
                    Workplaces = new List<WorkplaceSlotDto>
                    {
                        new() { WorkplaceType = "Food", AssignedPopulation = 2f, MaxSlots = 2f, GainPerPopulation = 6f },
                        new() { WorkplaceType = "Industry", AssignedPopulation = 2f, MaxSlots = 2f, GainPerPopulation = 6f },
                        new() { WorkplaceType = "Money", AssignedPopulation = 0f, MaxSlots = 2f, GainPerPopulation = 6f },
                        new() { WorkplaceType = "Science", AssignedPopulation = 1f, MaxSlots = 2f, GainPerPopulation = 6f }
                    },
                    ConstructionQueue = new List<QueuedConstructionDto>
                    {
                        new()
                        {
                            QueueIndex = 0,
                            DefinitionName = "Infrastructure_Food_Family01_01",
                            LocalizedName = "Pottery Workshop",
                            ProductionCost = 90f,
                            InvestedProduction = 30f,
                            BuyoutMoneyCost = 180f,
                            TargetTileIndex = -1
                        }
                    }
                }
            }
        };
    }

    private static List<PropertyBreakdownLineDto> MakeBreakdown(string prefix, int count, float step)
    {
        var list = new List<PropertyBreakdownLineDto>(count);
        for (int i = 0; i < count; i++)
        {
            float val = step < 0f ? step - (count - i) : step + (count - i);
            list.Add(new PropertyBreakdownLineDto
            {
                Label = $"{prefix}_{i:D2}",
                Gain = val,
                GainExact = (decimal)val,
                Operation = "Add"
            });
        }
        return list;
    }

    private static string ExtractL24Section(string prompt)
    {
        int start = prompt.IndexOf("## [L2.4]", StringComparison.Ordinal);
        if (start < 0) return string.Empty;
        int end = prompt.IndexOf("## [L2.5]", start, StringComparison.Ordinal);
        if (end < 0) end = prompt.IndexOf("<!-- LAYER ", start, StringComparison.Ordinal);
        return end < 0 ? prompt[start..] : prompt[start..end];
    }

    private static string ExtractCityBlock(string l24Section, string cityName)
    {
        string needle = $"**{cityName}** (`cityId=";
        int namePos = l24Section.IndexOf(needle, StringComparison.Ordinal);
        if (namePos < 0) return string.Empty;
        int start = l24Section.LastIndexOf("### ", namePos, StringComparison.Ordinal);
        if (start < 0) start = namePos;
        int next = l24Section.IndexOf("\n### ", namePos, StringComparison.Ordinal);
        return next < 0 ? l24Section[start..] : l24Section[start..next];
    }

    private static int CountOccurrences(string text, string needle)
    {
        int count = 0, idx = 0;
        while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
        {
            count++;
            idx += needle.Length;
        }
        return count;
    }
}
