using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class DeepRound16BEconomyBreakdownAndResourceTotalsTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat = 1, string empireName = "Swedes", int turn = 420) =>
        new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r16b",
                LoadId = "load-r16b",
                SandboxFrame = 4200,
                Turn = turn,
                WorldWidth = 76,
                WorldHeight = 43,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = empireName,
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Egyptians", IsSelf = seat == 0, IsAlive = true },
                    new() { EmpireIndex = 1, EmpireName = "Swedes", IsSelf = seat == 1, IsAlive = true },
                    new() { EmpireIndex = 2, EmpireName = "Brazilians", IsSelf = seat == 2, IsAlive = true },
                    new() { EmpireIndex = 3, EmpireName = "Soviets", IsSelf = seat == 3, IsAlive = true }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 6,
                CurrentFactionName = seat == 2 ? "Civilization_Era6_Brazil" : "Civilization_Era6_Sweden",
                CurrentFactionLocalizedName = empireName,
                AffinityOrientation = seat == 2 ? "Agrarian" : "Scientist",
                EraStarsEarned = 12,
                EraStarsRequired = 0,
                IsNextEraUnlocked = false
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 50000f,
                MoneyStockExact = 50000m,
                MoneyNet = 4280f,
                MoneyNetExact = 4280m,
                InfluenceStock = 12000f,
                InfluenceNet = 450f,
                ResearchNet = 9800f,
                Stability = 92f,
                CityCountingTowardCap = 5,
                CityCap = 7
            },
            Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 1001UL,
                    Name = "Stockholm",
                    Status = "City",
                    Yields = new FimsDto { Money = 12000f }
                },
                new()
                {
                    SettlementGuid = 1002UL,
                    Name = "Uppsala",
                    Status = "City",
                    Yields = new FimsDto { Money = 8000f }
                }
            }
        };

    public static void Run(ref int passed, ref int failed)
    {
        int localPassed = passed;
        int localFailed = failed;
        Run((name, test) =>
        {
            try
            {
                test();
                localPassed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                localFailed++;
                Console.WriteLine($"  [FAIL] {name} -> {ex.Message}\n{ex.StackTrace}");
            }
        });
        passed = localPassed;
        failed = localFailed;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR16B-1: Money Breakdown annotates negative Tag_Empire_Major upkeep rows (StandingArmyUpkeep, ForeignTradeUpkeep, StandingArmy+TradeUpkeep) while keeping positive, unmatched, Percent, and non-Money rows untouched", () =>
        {
            var view = BuildBaseView();
            view.Economy.UnitCollectionUpkeep = -16370f;
            view.Economy.UnitCollectionUpkeepExact = -16370m;
            view.Economy.TradeUpkeep = 100f;
            view.Economy.TradeUpkeepExact = 100m;
            view.Economy.MoneyBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Settlement", SourceType = "Settlement", Operation = "Add", Gain = 12000f, GainExact = 12000m },
                new() { Label = "Settlement", SourceType = "Settlement", Operation = "Add", Gain = 8000f, GainExact = 8000m },
                new() { Label = "Tag_Empire_Major", DescriptorName = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Add", Gain = -16370f, GainExact = -16370m },
                new() { Label = "Tag_Empire_Major", DescriptorName = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Sub", Gain = -100f, GainExact = -100m },
                new() { Label = "Tag_Empire_Major", DescriptorName = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Add", Gain = 50f, GainExact = 50m },
                new() { Label = "Tag_Empire_Major", DescriptorName = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Add", Gain = -4200f, GainExact = -4200m },
                new() { Label = "Tag_Empire_Major", DescriptorName = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Percent", Gain = -100f, GainExact = -100m },
                new() { Label = "Effect_Civic_Maintenance", DescriptorName = "Effect_Civic_Maintenance", SourceType = "MajorEmpire", Operation = "Add", Gain = -100f, GainExact = -100m }
            };
            // Non-Money breakdown must NEVER receive Money upkeep annotations.
            view.Economy.InfluenceBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Tag_Empire_Major", DescriptorName = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Add", Gain = -16370f, GainExact = -16370m }
            };

            string panel = EnginePanelInspector.InspectPanel(view, "economy", null);
            string moneyLine = panel.Split('\n').Single(l => l.Contains("**Money Breakdown (Engine Native Modifiers)**", StringComparison.Ordinal));
            string infLine = panel.Split('\n').Single(l => l.Contains("**Influence Breakdown (Engine Native Modifiers)**", StringComparison.Ordinal));

            Assert(moneyLine.Contains("Tag_Empire_Major [Add] (StandingArmyUpkeep): `-16370`", StringComparison.Ordinal) &&
                   moneyLine.Contains("Tag_Empire_Major [Sub] (ForeignTradeUpkeep): `-100`", StringComparison.Ordinal) &&
                   moneyLine.Contains("Tag_Empire_Major [Add]: `+50`", StringComparison.Ordinal) &&
                   !moneyLine.Contains("(StandingArmyUpkeep): `+50`", StringComparison.Ordinal) &&
                   moneyLine.Contains("Tag_Empire_Major [Add]: `-4200`", StringComparison.Ordinal) &&
                   moneyLine.Contains("Tag_Empire_Major [Percent]: `-100`", StringComparison.Ordinal) &&
                   !moneyLine.Contains("Effect_Civic_Maintenance [Add] (ForeignTradeUpkeep)", StringComparison.Ordinal) &&
                   moneyLine.IndexOf("(ForeignTradeUpkeep)", StringComparison.Ordinal) ==
                       moneyLine.LastIndexOf("(ForeignTradeUpkeep)", StringComparison.Ordinal),
                $"Money Breakdown upkeep annotation mismatch:\n{moneyLine}");

            Assert(infLine.Contains("Tag_Empire_Major [Add]: `-16370`", StringComparison.Ordinal) &&
                   !infLine.Contains("StandingArmyUpkeep", StringComparison.Ordinal),
                $"Influence Breakdown must never receive Money upkeep annotations:\n{infLine}");

            // Combined StandingArmy + ForeignTrade single Tag_Empire_Major row.
            var combinedView = BuildBaseView();
            combinedView.Economy.UnitCollectionUpkeep = 17f;
            combinedView.Economy.UnitCollectionUpkeepExact = 17m;
            combinedView.Economy.TradeUpkeep = 94.16f;
            combinedView.Economy.TradeUpkeepExact = 94.16m;
            combinedView.Economy.MoneyBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Settlement", SourceType = "Settlement", Operation = "Add", Gain = 200f, GainExact = 200m },
                new() { Label = "Tag_Empire_Major", Gain = -111.16f, GainExact = -111.16m }
            };
            string combinedPanel = EnginePanelInspector.InspectPanel(combinedView, "economy", null);
            string combinedMoneyLine = combinedPanel.Split('\n').Single(l => l.Contains("**Money Breakdown (Engine Native Modifiers)**", StringComparison.Ordinal));
            Assert(combinedMoneyLine.Contains("Tag_Empire_Major (StandingArmy+TradeUpkeep): `-111.16`", StringComparison.Ordinal),
                $"Combined standing army + foreign trade upkeep row must annotate (StandingArmy+TradeUpkeep):\n{combinedMoneyLine}");

            // Pure ForeignTradeUpkeep when StandingArmyUpkeep == 0.
            var tradeOnlyView = BuildBaseView();
            tradeOnlyView.Economy.UnitCollectionUpkeep = 0f;
            tradeOnlyView.Economy.UnitCollectionUpkeepExact = 0m;
            tradeOnlyView.Economy.TradeUpkeep = 313.3f;
            tradeOnlyView.Economy.TradeUpkeepExact = 313.3m;
            tradeOnlyView.Economy.MoneyBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Tag_Empire_Major", Operation = "Sub", Gain = -313.3f, GainExact = -313.3m }
            };
            string tradeOnlyPanel = EnginePanelInspector.InspectPanel(tradeOnlyView, "economy", null);
            Assert(tradeOnlyPanel.Contains("Tag_Empire_Major [Sub] (ForeignTradeUpkeep): `-313.3`", StringComparison.Ordinal),
                $"Pure foreign trade upkeep row with 0 army upkeep must annotate (ForeignTradeUpkeep):\n{tradeOnlyPanel}");

            // Direct helper edge cases: 0.01m tolerance, equal army==trade priority, unknown/zero/overflow safety.
            var approxArmyRow = new PropertyBreakdownLineDto { Label = "Tag_Empire_Major", Operation = "Add", GainExact = -16370.005m };
            Assert(EnginePanelInspector.ResolveTagEmpireMajorUpkeepAnnotation(approxArmyRow, -16370m, 100m) == "(StandingArmyUpkeep)",
                "Within 0.01m tolerance must match (StandingArmyUpkeep).");
            var tieRow = new PropertyBreakdownLineDto { Label = "Tag_Empire_Major", Operation = "Sub", GainExact = -100m };
            Assert(EnginePanelInspector.ResolveTagEmpireMajorUpkeepAnnotation(tieRow, 100m, 100m) == "(StandingArmyUpkeep)",
                "Equal army and trade upkeep must not mis-tag as ForeignTradeUpkeep when not distinct.");
            var unknownRow = new PropertyBreakdownLineDto { Label = "Tag_Empire_Major", Operation = "Add", Gain = null, GainExact = null };
            Assert(EnginePanelInspector.ResolveTagEmpireMajorUpkeepAnnotation(unknownRow, 100m, 50m) == null &&
                   EnginePanelInspector.ResolveTagEmpireMajorUpkeepAnnotation(tieRow, null, null) == null &&
                   EnginePanelInspector.ResolveTagEmpireMajorUpkeepAnnotation(tieRow, decimal.MinValue, decimal.MaxValue) == null,
                "Unknown gain, null upkeeps, and decimal boundary values must safely return null.");
        });

        runTest("DeepR16B-2: Zero-value breakdown collapsing disambiguates colliding and multi-SourceType rows while keeping uniform/non-colliding rows byte-identical", () =>
        {
            // Live T420 E1 shape: non-zero Tag_Empire_Major [Add] (-16370) + 25 zero rows including
            // MajorEmpire Add:0, NationalProject Add:0, MajorEmpire Sub:0, 18x Silver Tongues [Add], 4x MinorRelation_Base.
            var view = BuildBaseView();
            view.Economy.UnitCollectionUpkeep = -16370f;
            view.Economy.UnitCollectionUpkeepExact = -16370m;
            view.Economy.TradeUpkeep = 0f;
            view.Economy.TradeUpkeepExact = 0m;
            view.Economy.MoneyBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Settlement", SourceType = "Settlement", Operation = "Add", Gain = 12000f, GainExact = 12000m },
                new() { Label = "Settlement", SourceType = "Settlement", Operation = "Add", Gain = 8000f, GainExact = 8000m },
                new() { Label = "Tag_Empire_Major", DescriptorName = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Add", Gain = -16370f, GainExact = -16370m },
                new() { Label = "Tag_Empire_Major", DescriptorName = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Add", Gain = 0f, GainExact = 0m },
                new() { Label = "Tag_Empire_Major", DescriptorName = "Tag_Empire_Major", SourceType = "NationalProject", Operation = "Add", Gain = 0f, GainExact = 0m },
                new() { Label = "Tag_Empire_Major", DescriptorName = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Sub", Gain = 0f, GainExact = 0m }
            };
            for (int i = 0; i < 18; i++)
                view.Economy.MoneyBreakdown.Add(new PropertyBreakdownLineDto { Label = "Silver Tongues", SourceType = "MajorEmpire", Operation = "Add", Gain = 0f, GainExact = 0m });
            for (int i = 0; i < 4; i++)
                view.Economy.MoneyBreakdown.Add(new PropertyBreakdownLineDto { Label = "MinorRelation_Base", Gain = 0f, GainExact = 0m });

            string panel = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(panel.Contains("Tag_Empire_Major [Add] (StandingArmyUpkeep): `-16370`", StringComparison.Ordinal) &&
                   panel.Contains("Zero-value modifiers (25): Silver Tongues [Add] (x18), MinorRelation_Base (x4), Tag_Empire_Major [MajorEmpire, Add], Tag_Empire_Major [NationalProject, Add], Tag_Empire_Major [Sub]", StringComparison.Ordinal) &&
                   !panel.Contains("Tag_Empire_Major [Add] (x2)", StringComparison.Ordinal),
                $"Colliding/multi-SourceType zero rows must disambiguate while uniform rows stay byte-identical:\n{panel}");

            // Multi-SourceType disambiguation without any non-zero collision (including empty Operation).
            var multiSourceNoCollision = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Add", GainExact = 0m },
                new() { Label = "Tag_Empire_Major", SourceType = "NationalProject", Operation = "Add", GainExact = 0m },
                new() { Label = "Tag_Empire_Major", SourceType = "MajorEmpire", GainExact = 0m },
                new() { Label = "Tag_Empire_Major", SourceType = "NationalProject", GainExact = 0m }
            };
            string multiSummary = EnginePanelInspector.FormatCollapsedZeroValueModifiers(multiSourceNoCollision, new List<PropertyBreakdownLineDto>());
            Assert(multiSummary == "Zero-value modifiers (4): Tag_Empire_Major [MajorEmpire, Add], Tag_Empire_Major [MajorEmpire], Tag_Empire_Major [NationalProject, Add], Tag_Empire_Major [NationalProject]",
                $"Multi-SourceType zero rows must disambiguate even without non-zero collision. Got: {multiSummary}");

            // Single-source collision with a non-zero row still disambiguates using SourceType.
            var singleSourceCollisionZeros = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Add", GainExact = 0m },
                new() { Label = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Add", GainExact = 0m },
                new() { Label = "MinorRelation_Base", GainExact = 0m }
            };
            var singleSourceCollisionNonZeros = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Add", GainExact = -16370m }
            };
            string singleCollSummary = EnginePanelInspector.FormatCollapsedZeroValueModifiers(singleSourceCollisionZeros, singleSourceCollisionNonZeros);
            Assert(singleCollSummary == "Zero-value modifiers (3): Tag_Empire_Major [MajorEmpire, Add] (x2), MinorRelation_Base",
                $"Single-source zero rows colliding with non-zero key must include SourceType. Got: {singleCollSummary}");

            // DeepRound02C & DeepRound12B byte-identical compatibility for null-source / uniform non-colliding rows.
            var dist35 = Enumerable.Range(0, 35)
                .Select(_ => new PropertyBreakdownLineDto { Label = "District", GainExact = 0m })
                .ToList();
            Assert(EnginePanelInspector.FormatCollapsedZeroValueModifiers(dist35, new List<PropertyBreakdownLineDto> { new() { Label = "District", GainExact = -7m } })
                   == "Zero-value modifiers (35): District (x35)",
                "Null-source District (x35) must remain 100% byte-identical even when colliding.");

            var distAdd4 = Enumerable.Range(0, 4)
                .Select(_ => new PropertyBreakdownLineDto { Label = "District", Operation = "Add", GainExact = 0m })
                .ToList();
            Assert(EnginePanelInspector.FormatCollapsedZeroValueModifiers(distAdd4, new List<PropertyBreakdownLineDto> { new() { Label = "District", Operation = "Add", GainExact = 6m } })
                   == "Zero-value modifiers (4): District [Add] (x4)",
                "Null-source District [Add] (x4) must remain 100% byte-identical without empty SourceType commas.");
        });

        runTest("DeepR16B-3: Resource Ledger header surfaces live Own Extracted Deposits (Liege E1 172/70 vs Vassal E2 25/16) alongside pooled TotalAccess and handles zero/empty/invalid states cleanly", () =>
        {
            static List<EmpireResourceStateDto> BuildPooledResources(int ownStrat, int ownLux) =>
                new()
                {
                    new()
                    {
                        Name = "Strategic01", MapResourceName = "Resource_Strategic01", LocalizedName = "Horses",
                        IsStrategic = true, HasAppeared = true, IsDiscovered = true, IsExtractionUnlocked = true,
                        TotalAccessCount = 304f, TotalAccessCountExact = 304m,
                        ExtractedInOwnTerritories = ownStrat, DepositsInOwnTerritories = ownStrat, ProducedAccessCount = ownStrat
                    },
                    new()
                    {
                        Name = "Luxury01", MapResourceName = "Resource_Luxury01", LocalizedName = "Dye",
                        IsStrategic = false, HasAppeared = true, IsDiscovered = true, IsExtractionUnlocked = true,
                        TotalAccessCount = 86f, TotalAccessCountExact = 86m,
                        ExtractedInOwnTerritories = ownLux, DepositsInOwnTerritories = ownLux, ProducedAccessCount = ownLux
                    }
                };

            // Liege E1: 172 own extracted strategics, 70 own extracted luxuries, pooled access 304/86.
            var liegeView = BuildBaseView(seat: 1, empireName: "Swedes");
            liegeView.Economy.ExtractedStrategicsCount = 172;
            liegeView.Economy.ExtractedLuxuriesCount = 70;
            liegeView.Economy.Resources = BuildPooledResources(ownStrat: 172, ownLux: 70);

            string liegePanel = EnginePanelInspector.InspectPanel(liegeView, "economy", null);
            Assert(liegePanel.Contains("- **Own Extracted Deposits**: Strategic=`172`, Luxury=`70` *(distinct from pooled `TotalAccess`, which also includes foreign trade & Liege/Vassal sharing)*", StringComparison.Ordinal) &&
                   liegePanel.Contains("TotalAccess=`304`", StringComparison.Ordinal) &&
                   liegePanel.Contains("TotalAccess=`86`", StringComparison.Ordinal),
                $"Liege E1 economy panel must surface Own Extracted Deposits 172/70 alongside pooled TotalAccess:\n{liegePanel}");

            // Vassal E2: 25 own extracted strategics, 16 own extracted luxuries, SAME pooled access 304/86.
            var vassalView = BuildBaseView(seat: 2, empireName: "Brazilians");
            vassalView.Economy.ExtractedStrategicsCount = 25;
            vassalView.Economy.ExtractedLuxuriesCount = 16;
            vassalView.Economy.Resources = BuildPooledResources(ownStrat: 25, ownLux: 16);

            string vassalPanel = EnginePanelInspector.InspectPanel(vassalView, "economy", null);
            Assert(vassalPanel.Contains("- **Own Extracted Deposits**: Strategic=`25`, Luxury=`16` *(distinct from pooled `TotalAccess`, which also includes foreign trade & Liege/Vassal sharing)*", StringComparison.Ordinal) &&
                   vassalPanel.Contains("TotalAccess=`304`", StringComparison.Ordinal) &&
                   vassalPanel.Contains("TotalAccess=`86`", StringComparison.Ordinal) &&
                   !vassalPanel.Contains("Strategic=`172`", StringComparison.Ordinal),
                $"Vassal E2 economy panel must surface Own Extracted Deposits 25/16 alongside pooled TotalAccess:\n{vassalPanel}");

            // Early-game empire with discovered resources and native 0/0 extracted deposits preserves explicit 0.
            var earlyView = BuildBaseView(seat: 0, empireName: "Egyptians", turn: 12);
            earlyView.Economy.ExtractedStrategicsCount = 0;
            earlyView.Economy.ExtractedLuxuriesCount = 0;
            earlyView.Economy.Resources = BuildPooledResources(ownStrat: 0, ownLux: 0);
            string earlyPanel = EnginePanelInspector.InspectPanel(earlyView, "economy", null);
            Assert(earlyPanel.Contains("- **Own Extracted Deposits**: Strategic=`0`, Luxury=`0`", StringComparison.Ordinal),
                $"Native 0/0 extracted deposits with populated Resources must display explicit 0:\n{earlyPanel}");

            // Empty stub view (0/0 and empty Resources) omits the line cleanly.
            var emptyView = BuildBaseView();
            emptyView.Economy.ExtractedStrategicsCount = 0;
            emptyView.Economy.ExtractedLuxuriesCount = 0;
            emptyView.Economy.Resources = new List<EmpireResourceStateDto>();
            string emptyPanel = EnginePanelInspector.InspectPanel(emptyView, "economy", null);
            Assert(!emptyPanel.Contains("Own Extracted Deposits", StringComparison.Ordinal),
                $"Empty stub economy view (0/0, 0 resources) must omit Own Extracted Deposits:\n{emptyPanel}");

            // Positive extracted count displays even when Resources list is empty; negative sentinels stay fail-closed.
            var countOnlyEco = new EconomyAndResourcesState { ExtractedStrategicsCount = 4, ExtractedLuxuriesCount = 0 };
            string? countOnlyLine = EnginePanelInspector.FormatOwnExtractedDepositsSummary(countOnlyEco);
            Assert(countOnlyLine != null && countOnlyLine.Contains("Strategic=`4`, Luxury=`0`", StringComparison.Ordinal),
                $"Positive extracted count with empty Resources must display cleanly. Got: `{countOnlyLine}`");

            Assert(EnginePanelInspector.FormatOwnExtractedDepositsSummary(null) == null &&
                   EnginePanelInspector.FormatOwnExtractedDepositsSummary(new EconomyAndResourcesState { ExtractedStrategicsCount = -1, ExtractedLuxuriesCount = -1, Resources = BuildPooledResources(0, 0) }) == null &&
                   EnginePanelInspector.FormatOwnExtractedDepositsSummary(new EconomyAndResourcesState { ExtractedStrategicsCount = 5, ExtractedLuxuriesCount = -1 })!.Contains("Strategic=`5`, Luxury=`unknown`", StringComparison.Ordinal),
                "Null or negative sentinel extracted counts must remain strictly fail-closed.");
        });

        runTest("DeepR16B-4: Strict Round 16B file line caps (EconomyAndTradePanels<=980, SettlementDynamics<=980), helper placement in SettlementDynamics.cs, and zero LocalEmpire/EffectMapper", () =>
        {
            string root = FindRepoRoot();
            var owned = new (string RelPath, int MaxLines, bool CheckCliHygiene)[]
            {
                ("src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/SettlementDynamics.cs", 980, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound16BEconomyBreakdownAndResourceTotalsTests.cs", 980, false)
            };

            foreach (var (relPath, maxLines, checkCliHygiene) in owned)
            {
                string full = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing Round 16B owned file: {relPath}");
                string[] lines = File.ReadAllLines(full);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"Round 16B file {relPath} has {lines.Length} lines (strict limit <= {maxLines}).");
                if (checkCliHygiene)
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !raw.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                        $"Round 16B CliHost file {relPath} must contain zero LocalEmpire or EffectMapper references.");
                }
            }

            string econSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "EconomyAndTradePanels.cs"));
            string dynSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "SettlementDynamics.cs"));
            Assert(dynSrc.Contains("ResolveTagEmpireMajorUpkeepAnnotation(", StringComparison.Ordinal) &&
                   dynSrc.Contains("FormatCollapsedZeroValueModifiers(", StringComparison.Ordinal) &&
                   dynSrc.Contains("FormatOwnExtractedDepositsSummary(", StringComparison.Ordinal) &&
                   !econSrc.Contains("ResolveTagEmpireMajorUpkeepAnnotation(", StringComparison.Ordinal) &&
                   !econSrc.Contains("string FormatCollapsedZeroValueModifiers(", StringComparison.Ordinal) &&
                   !econSrc.Contains("string? FormatOwnExtractedDepositsSummary(", StringComparison.Ordinal),
                "Round 16B breakdown annotation, zero disambiguation, and extracted deposit summary helpers must live in SettlementDynamics.cs (keeping EconomyAndTradePanels.cs compact).");
        });
    }
}
