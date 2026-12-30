using System.Text;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class DeepRound10DTabsEconomyLuxuriesAndFormulasTests
{
    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR10D-1: Unknown tab allowlist and view_panel tab schema enum both include minors, and view_panel(tab=minors) renders Independent Peoples", () =>
        {
            var view = MakeBaseView();
            view.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
            {
                MinorEmpireIndex = 5,
                Name = "Minoans",
                Status = "Zenith",
                EraIndex = 3,
                IsPeaceful = true
            });

            string unknownOut = EnginePanelInspector.InspectPanel(view, "bogus_tab_name", null);
            Assert(unknownOut.Contains("Unknown tab `bogus_tab_name`.", StringComparison.Ordinal),
                $"Expected Unknown tab error message, got:\n{unknownOut}");
            string[] expectedTabs =
            {
                "rules", "territories", "empire", "events", "notifications", "deeds", "trade",
                "religion", "civics", "research", "cultures", "economy", "cities", "wonders",
                "diplomacy", "minors", "messages", "military", "notes"
            };
            foreach (string expectedTab in expectedTabs)
            {
                Assert(unknownOut.Contains($"`{expectedTab}`", StringComparison.Ordinal),
                    $"Unknown tab valid-tabs message must include `{expectedTab}`:\n{unknownOut}");
            }

            var viewPanelSpec = TurnToolCatalog.AllSpecs["view_panel"];
            var schemaElem = JsonSerializer.SerializeToElement(viewPanelSpec.OpenAiDefinition);
            var tabEnum = schemaElem
                .GetProperty("function")
                .GetProperty("parameters")
                .GetProperty("properties")
                .GetProperty("tab")
                .GetProperty("enum")
                .EnumerateArray()
                .Select(e => e.GetString() ?? string.Empty)
                .ToList();
            Assert(tabEnum.Contains("minors", StringComparer.Ordinal),
                $"view_panel tab schema enum must include `minors`. Actual: [{string.Join(", ", tabEnum)}]");
            foreach (string expectedTab in expectedTabs)
            {
                Assert(tabEnum.Contains(expectedTab, StringComparer.Ordinal),
                    $"view_panel tab schema enum missing `{expectedTab}`. Actual: [{string.Join(", ", tabEnum)}]");
            }

            var minorsRes = CallViewPanel(view, "minors", null);
            Assert(minorsRes.Succeeded &&
                   minorsRes.TargetKey == "minors" &&
                   !minorsRes.Feedback.Contains("Unknown tab", StringComparison.Ordinal) &&
                   minorsRes.Feedback.Contains("## Independent Peoples", StringComparison.Ordinal) &&
                   minorsRes.Feedback.Contains("Minoans", StringComparison.Ordinal),
                $"view_panel(tab=\"minors\") must succeed and render Independent Peoples:\n{minorsRes.Feedback}");
        });

        runTest("DeepR10D-2: tab=\"science\" routes cleanly to research (preserving targetId) and tab=\"eras_stars\"/\"era_stars\" routes to rules/eras_stars", () =>
        {
            var view = MakeBaseView();
            view.EraAndCulture.CurrentEraIndex = 5;
            view.Technology = new TechnologyCompleteState
            {
                CompletedCount = 30,
                AvailableCount = 1,
                QueueObserved = true,
                QueueSource = ResearchVisibility.Department,
                QueueViewerEmpireIndex = view.Meta.EmpireIndex,
                ResearchNet = 400f,
                ResearchNetExact = 400m,
                AllTechnologies = new List<TechnologyNodeDto>
                {
                    new()
                    {
                        DefinitionName = "Technology_Era5_Patronage",
                        LocalizedName = "Patronage",
                        EraIndex = 5,
                        State = "Available",
                        Cost = 2000f,
                        CostExact = 2000m,
                        InvestedScience = 400f,
                        InvestedScienceExact = 400m
                    }
                }
            };

            string directScience = EnginePanelInspector.InspectPanel(view, "science", null);
            Assert(!directScience.Contains("Unknown tab", StringComparison.Ordinal) &&
                   directScience.Contains("Technology_Era5_Patronage", StringComparison.Ordinal),
                $"EnginePanelInspector.InspectPanel(tab=\"science\") must route to research:\n{directScience}");

            var scienceOverview = CallViewPanel(view, "science", null);
            Assert(scienceOverview.Succeeded &&
                   scienceOverview.TargetKey == "research" &&
                   !scienceOverview.Feedback.Contains("Unknown tab", StringComparison.Ordinal) &&
                   scienceOverview.Feedback.Contains("Technology_Era5_Patronage", StringComparison.Ordinal),
                $"view_panel(tab=\"science\") must normalize to research:\n{scienceOverview.Feedback}");

            var scienceEra5 = CallViewPanel(view, "science", "era:5");
            Assert(scienceEra5.Succeeded &&
                   scienceEra5.TargetKey == "research" &&
                   !scienceEra5.Feedback.Contains("Unknown tab", StringComparison.Ordinal) &&
                   scienceEra5.Feedback.Contains("Technology_Era5_Patronage", StringComparison.Ordinal),
                $"view_panel(tab=\"science\", targetId=\"era:5\") must preserve targetId and route to research groups:\n{scienceEra5.Feedback}");

            var erasStars = CallViewPanel(view, "eras_stars", null);
            Assert(erasStars.Succeeded &&
                   erasStars.TargetKey == "rules:eras_stars" &&
                   !erasStars.Feedback.Contains("Unknown tab", StringComparison.Ordinal) &&
                   erasStars.Feedback.Contains("Match rules: eras_stars", StringComparison.Ordinal),
                $"view_panel(tab=\"eras_stars\") must normalize to rules/eras_stars:\n{erasStars.Feedback}");

            var eraStarsSingular = CallViewPanel(view, "era_stars", "");
            Assert(eraStarsSingular.Succeeded &&
                   eraStarsSingular.TargetKey == "rules:eras_stars" &&
                   !eraStarsSingular.Feedback.Contains("Unknown tab", StringComparison.Ordinal) &&
                   eraStarsSingular.Feedback.Contains("Match rules: eras_stars", StringComparison.Ordinal),
                $"view_panel(tab=\"era_stars\") must normalize to rules/eras_stars:\n{eraStarsSingular.Feedback}");

            var explicitTarget = CallViewPanel(view, "eras_stars", "speed_endgame");
            Assert(explicitTarget.Succeeded &&
                   explicitTarget.TargetKey == "rules:speed_endgame" &&
                   explicitTarget.Feedback.Contains("Match rules: speed_endgame", StringComparison.Ordinal),
                $"Explicit non-empty targetId on tab=\"eras_stars\" must be preserved:\n{explicitTarget.Feedback}");
        });

        runTest("DeepR10D-3: MoneyBreakdown prints all 6 non-settlement modifiers without +1 more and reconciles named Venetian +27.0 settlement modifiers against ControlledCityYieldSum", () =>
        {
            var view = MakeBaseView();
            view.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 1001UL, Name = "Venice", Status = "City",
                    Yields = new FimsDto { Money = 14000.5f },
                    LiveMeasures = new SettlementLiveMeasuresDto { ExactYields = new CityYieldsExactDto { Money = 14000.5m } }
                },
                new()
                {
                    SettlementGuid = 1002UL, Name = "Genoa", Status = "City",
                    Yields = new FimsDto { Money = 12368.268f },
                    LiveMeasures = new SettlementLiveMeasuresDto { ExactYields = new CityYieldsExactDto { Money = 12368.268m } }
                }
            };
            // SettlementsIncome = 26368.768 + 9 + 18 = 26395.768
            // Upkeep = 100, Trade = 62.78 -> Base net = 26232.988
            // Percent = +500, Non-settlement non-percent (6 modifiers) = 220 + 80 + 45 + 30 + 10 + 5 = +390 -> Total net = 27122.988
            view.Economy.MoneyNet = 27122.988f;
            view.Economy.MoneyNetExact = 27122.988m;
            view.Economy.UnitCollectionUpkeep = 100f;
            view.Economy.UnitCollectionUpkeepExact = 100m;
            view.Economy.TradeUpkeep = 62.78f;
            view.Economy.TradeUpkeepExact = 62.78m;
            view.Economy.MoneyBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Settlement", SourceType = "Settlement", Operation = "Add", Gain = 14000.5f, GainExact = 14000.5m },
                new() { Label = "Settlement", SourceType = "Settlement", Operation = "Add", Gain = 12368.268f, GainExact = 12368.268m },
                new() { Label = "Effect_LegacyTrait_Era4_VenetianRepublic", DescriptorName = "Effect_LegacyTrait_Era4_VenetianRepublic", SourceType = "Settlement", Operation = "Add", Gain = 9f, GainExact = 9m },
                new() { Label = "Effect_LegacyTrait_Era4_VenetianRepublic", DescriptorName = "Effect_LegacyTrait_Era4_VenetianRepublic", SourceType = "Settlement", Operation = "Add", Gain = 18f, GainExact = 18m },
                new() { Label = "Tag_Empire_Major", DescriptorName = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Sub", Gain = -100f, GainExact = -100m },
                new() { Label = "Tag_Empire_Major", DescriptorName = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Sub", Gain = -62.78f, GainExact = -62.78m },
                new() { Label = "Effect_EmpireBonus_TradeMoney", DescriptorName = "Effect_EmpireBonus_TradeMoney", SourceType = "MajorEmpire", Operation = "Percent", Gain = 500f, GainExact = 500m },
                new() { Label = "Effect_LegacyTrait_Era3_GhanaEmpire", DescriptorName = "Effect_LegacyTrait_Era3_GhanaEmpire", SourceType = "MajorEmpire", Operation = "Add", Gain = 220f, GainExact = 220m },
                new() { Label = "Tag_Empire_Major", DescriptorName = "Tag_Empire_Major", SourceType = "MajorEmpire", Operation = "Add", Gain = 80f, GainExact = 80m },
                new() { Label = "Effect_Civic_TradeLaw", DescriptorName = "Effect_Civic_TradeLaw", SourceType = "MajorEmpire", Operation = "Add", Gain = 45f, GainExact = 45m },
                new() { Label = "Effect_Tenet_Wealth", DescriptorName = "Effect_Tenet_Wealth", SourceType = "MajorEmpire", Operation = "Add", Gain = 30f, GainExact = 30m },
                new() { Label = "SatelliteCityBonuses1", DescriptorName = "SatelliteCityBonuses1", SourceType = "MajorEmpire", Operation = "Add", Gain = 10f, GainExact = 10m },
                new() { Label = "Effect_MinorBonus_TradingCharter", DescriptorName = "Effect_MinorBonus_TradingCharter", SourceType = "MajorEmpire", Operation = "Add", Gain = 5f, GainExact = 5m }
            };

            string panel = EnginePanelInspector.InspectPanel(view, "economy", null);
            string ledgerLine = panel.Split('\n').Single(l => l.Contains("**Empire Money Ledger Breakdown**", StringComparison.Ordinal));
            Assert(ledgerLine.Contains("SettlementsIncome=`+26395.768/t` (engine modifier sum)", StringComparison.Ordinal) &&
                   ledgerLine.Contains("ControlledCityYieldSum=`+26368.768/t`", StringComparison.Ordinal) &&
                   ledgerLine.Contains("NamedSettlementModifiers=`+27.0/t`", StringComparison.Ordinal) &&
                   ledgerLine.Contains("Effect_LegacyTrait_Era4_VenetianRepublic", StringComparison.Ordinal) &&
                   ledgerLine.Contains("x2: `+27`", StringComparison.Ordinal) &&
                   ledgerLine.Contains("ControlledCityYieldSum + NamedSettlementModifiers = SettlementsIncome", StringComparison.Ordinal) &&
                   panel.Contains("Settlement [Add] (x2 settlements, matches ControlledCityYieldSum): `+26368.768`", StringComparison.Ordinal),
                $"Expected exact 100.000% Venetian +27.0 reconciliation between ControlledCityYieldSum and SettlementsIncome:\n{panel}");

            Assert(ledgerLine.Contains("[Non-settlement non-[Percent] modifier sum=`+390` across 6 modifier(s):", StringComparison.Ordinal) &&
                   ledgerLine.Contains("SatelliteCityBonuses1", StringComparison.Ordinal) &&
                   ledgerLine.Contains("`+10`", StringComparison.Ordinal) &&
                   ledgerLine.Contains("Effect_MinorBonus_TradingCharter", StringComparison.Ordinal) &&
                   ledgerLine.Contains("`+5`", StringComparison.Ordinal) &&
                   !ledgerLine.Contains(" more", StringComparison.Ordinal) &&
                   ledgerLine.Contains("; reconciles to MoneyNet]", StringComparison.Ordinal),
                $"All 6 non-settlement modifiers must print without +N more elision on the ledger line and reconcile to MoneyNet:\n{ledgerLine}");

            // Unknown gain on a named settlement modifier stays unknown (never coerced to 0).
            view.Economy.MoneyBreakdown[2].Gain = null;
            view.Economy.MoneyBreakdown[2].GainExact = null;
            string unknownNamed = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(unknownNamed.Contains("NamedSettlementModifiers=unknown", StringComparison.Ordinal) &&
                   unknownNamed.Contains("+1 unknown", StringComparison.Ordinal),
                $"Unknown named settlement modifier must stay explicitly unknown:\n{unknownNamed}");
        });

        runTest("DeepR10D-4: Luxury32..34 without WondrousDefinitionName omit phantom ManufactoryTech/Required share=50% and print No Wondrous Manufactory while Luxury31 and map luxuries stay intact", () =>
        {
            var view = MakeBaseView();
            view.Economy.Resources = new List<EmpireResourceStateDto>
            {
                new()
                {
                    Name = "Luxury31", MapResourceName = "Resource31", LocalizedName = "Weapons",
                    IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                    IsExtractionUnlocked = true,
                    TotalAccessCount = 5f, TotalAccessCountExact = 5m, ProducedAccessCount = 5m,
                    WondrousDefinitionName = "Extension_Wondrous_Resource31",
                    WondrousTechnologyName = "Technology_Era5_Patronage",
                    WondrousTechnologyKnown = true,
                    WondrousTechnologyResearched = true,
                    ResourceDepositSupremacyRatio = 0.5f,
                    ResourceDepositSupremacyRatioExact = 0.5m,
                    HasResourceSupremacy = true
                },
                // Pre-fix polluted DTO: even if stale Patronage/50% leaked onto Luxury32, panel must suppress them when WondrousDefinitionName is empty.
                new()
                {
                    Name = "Luxury32", MapResourceName = "Resource32", LocalizedName = "Pharmaceuticals",
                    IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                    IsExtractionUnlocked = true,
                    TotalAccessCount = 2f, TotalAccessCountExact = 2m, ProducedAccessCount = 2m,
                    WondrousDefinitionName = "",
                    WondrousTechnologyName = "Technology_Era5_Patronage",
                    WondrousTechnologyKnown = true,
                    WondrousTechnologyResearched = true,
                    ResourceDepositSupremacyRatio = 0.5f,
                    ResourceDepositSupremacyRatioExact = 0.5m
                },
                new()
                {
                    Name = "Luxury33", MapResourceName = "Resource33", LocalizedName = "Salted Beef",
                    IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                    IsExtractionUnlocked = true,
                    TotalAccessCount = 1f, TotalAccessCountExact = 1m, ProducedAccessCount = 1m,
                    WondrousDefinitionName = ""
                },
                new()
                {
                    Name = "Luxury34", MapResourceName = "Resource34", LocalizedName = "Paper",
                    IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                    IsExtractionUnlocked = true,
                    TotalAccessCount = 3f, TotalAccessCountExact = 3m, ProducedAccessCount = 3m,
                    WondrousDefinitionName = ""
                },
                new()
                {
                    Name = "Luxury11", MapResourceName = "Resource11", LocalizedName = "Salt",
                    IsStrategic = false, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                    IsExtractionUnlocked = true,
                    TotalAccessCount = 2f, TotalAccessCountExact = 2m, ProducedAccessCount = 2m,
                    WondrousDefinitionName = "Extension_Wondrous_Resource11",
                    WondrousTechnologyName = "Technology_Era5_Patronage",
                    WondrousTechnologyKnown = true,
                    WondrousTechnologyResearched = false,
                    ResourceDepositSupremacyRatio = 0.5f,
                    ResourceDepositSupremacyRatioExact = 0.5m
                }
            };

            string panel = EnginePanelInspector.InspectPanel(view, "economy", null);
            string[] lines = panel.Split('\n');
            string weaponsLine = lines.Single(l => l.Contains("ResourceId=`Luxury31`", StringComparison.Ordinal));
            string pharmaLine = lines.Single(l => l.Contains("ResourceId=`Luxury32`", StringComparison.Ordinal));
            string beefLine = lines.Single(l => l.Contains("ResourceId=`Luxury33`", StringComparison.Ordinal));
            string paperLine = lines.Single(l => l.Contains("ResourceId=`Luxury34`", StringComparison.Ordinal));
            string saltLine = lines.Single(l => l.Contains("ResourceId=`Luxury11`", StringComparison.Ordinal));

            foreach (string noManuLine in new[] { pharmaLine, beefLine, paperLine })
            {
                Assert(noManuLine.Contains("No Wondrous Manufactory", StringComparison.Ordinal) &&
                       !noManuLine.Contains("ManufactoryTech=", StringComparison.Ordinal) &&
                       !noManuLine.Contains("Required share=", StringComparison.Ordinal) &&
                       !noManuLine.Contains("Supremacy=", StringComparison.Ordinal),
                    $"Luxury without WondrousDefinitionName must print No Wondrous Manufactory and omit phantom tech/share:\n{noManuLine}");
            }

            Assert(weaponsLine.Contains("Supremacy=`5`", StringComparison.Ordinal) &&
                   weaponsLine.Contains("SupremacyMet=`True`", StringComparison.Ordinal) &&
                   weaponsLine.Contains("ManufactoryTech=Technology_Era5_Patronage known=True researched=True", StringComparison.Ordinal) &&
                   weaponsLine.Contains("Required share=50%", StringComparison.Ordinal) &&
                   weaponsLine.Contains("Extension_Wondrous_Resource31", StringComparison.Ordinal) &&
                   !weaponsLine.Contains("No Wondrous Manufactory", StringComparison.Ordinal),
                $"Luxury31 (Weapons) with Extension_Wondrous_Resource31 must keep SupremacyMet=True and Manufactory metadata:\n{weaponsLine}");

            Assert(saltLine.Contains("ManufactoryTech=Technology_Era5_Patronage known=True researched=False", StringComparison.Ordinal) &&
                   saltLine.Contains("Required share=50%", StringComparison.Ordinal) &&
                   saltLine.Contains("Extension_Wondrous_Resource11", StringComparison.Ordinal) &&
                   !saltLine.Contains("No Wondrous Manufactory", StringComparison.Ordinal),
                $"Map luxury Salt with real WondrousDefinitionName must keep ManufactoryTech and Required share:\n{saltLine}");
        });

        runTest("DeepR10D-5: CurrentRulesPanel tags all LegacyTrait_* formulas including ActionCost_LeverageAction_LegacyTrait_Upgrade_Diplomat as [culture-specific]", () =>
        {
            Assert(CurrentRulesPanel.IsCultureSpecificFormulaKey("ActionCost_LeverageAction_LegacyTrait_Upgrade_Diplomat"),
                "ActionCost_LeverageAction_LegacyTrait_Upgrade_Diplomat must classify as culture-specific.");
            Assert(CurrentRulesPanel.IsCultureSpecificFormulaKey("LegacyTrait_Era4_VenetianRepublic_Money"),
                "LegacyTrait_Era* formulas must stay culture-specific.");
            Assert(CurrentRulesPanel.IsCultureSpecificFormulaKey("LegacyTrait_CustomDiplomacyDiscount"),
                "Any LegacyTrait_* formula without _Era must classify as culture-specific.");
            Assert(!CurrentRulesPanel.IsCultureSpecificFormulaKey("TechnologyCost_Era4_Tier2") &&
                   !CurrentRulesPanel.IsCultureSpecificFormulaKey("GettingRansackedByMonsterMoralGain"),
                "Generic non-LegacyTrait formulas must not be tagged culture-specific.");

            var view = MakeBaseView();
            var rules = new MatchRulesSnapshotDto
            {
                GameId = view.Meta.GameId,
                Formulas = new Dictionary<string, LiveRpnFormulaDto>
                {
                    ["ActionCost_LeverageAction_LegacyTrait_Upgrade_Diplomat"] = new()
                    {
                        Key = "ActionCost_LeverageAction_LegacyTrait_Upgrade_Diplomat",
                        Category = "Diplomacy & Leverage",
                        InfixFormula = "100 * LeverageCostMultiplier"
                    },
                    ["TechnologyCost_Era4_Tier2"] = new()
                    {
                        Key = "TechnologyCost_Era4_Tier2",
                        Category = "Era Stars & Tech",
                        InfixFormula = "1400 * TechnologyCostMultiplier"
                    }
                }
            };

            string allFormulas = CurrentRulesPanel.Format(view, rules, null, "formulas");
            Assert(allFormulas.Contains("`ActionCost_LeverageAction_LegacyTrait_Upgrade_Diplomat` = `100 * LeverageCostMultiplier` [culture-specific]", StringComparison.Ordinal) &&
                   allFormulas.Contains("Diplomacy & Leverage (1, 1 culture-specific)", StringComparison.Ordinal) &&
                   !allFormulas.Contains("`TechnologyCost_Era4_Tier2` = `1400 * TechnologyCostMultiplier` [culture-specific]", StringComparison.Ordinal),
                $"CurrentRulesPanel must tag LegacyTrait_* without _Era as [culture-specific]:\n{allFormulas}");

            string filtered = CurrentRulesPanel.Format(view, rules, null, "formulas:culture-specific");
            Assert(filtered.Contains("ActionCost_LeverageAction_LegacyTrait_Upgrade_Diplomat", StringComparison.Ordinal) &&
                   !filtered.Contains("TechnologyCost_Era4_Tier2", StringComparison.Ordinal),
                $"formulas:culture-specific must include ActionCost_LeverageAction_LegacyTrait_Upgrade_Diplomat:\n{filtered}");
        });

        runTest("DeepR10D-6: Round 10D source hygiene, SandboxTooltipEvaluators guard order, zero LocalEmpire/EffectMapper, and strict line caps (CurrentRulesPanel.Sections<=900, others<=980)", () =>
        {
            string root = FindRepoRoot();
            string ReadCode(string relPath) => StripCSharpComments(File.ReadAllText(Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar))));

            string tooltipCode = ReadCode("src/HumankindLLMBridge/SandboxTooltipEvaluators.cs");
            int guardIdx = tooltipCode.IndexOf("if (string.IsNullOrWhiteSpace(dto.WondrousDefinitionName)) return;", StringComparison.Ordinal);
            int techIdx = tooltipCode.IndexOf("dto.WondrousTechnologyName", StringComparison.Ordinal);
            int ratioIdx = tooltipCode.IndexOf("dto.ResourceDepositSupremacyRatioExact", StringComparison.Ordinal);
            Assert(guardIdx >= 0 && techIdx > guardIdx && ratioIdx > guardIdx,
                "SandboxTooltipEvaluators must guard empty dto.WondrousDefinitionName BEFORE populating WondrousTechnologyName and ResourceDepositSupremacyRatio.");
            Assert(!tooltipCode.Contains("LocalEmpire", StringComparison.Ordinal) &&
                   !tooltipCode.Contains("EffectMapper", StringComparison.Ordinal),
                "SandboxTooltipEvaluators executable code must contain ZERO LocalEmpire or EffectMapper references.");

            string rulesSecCode = ReadCode("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs");
            Assert(rulesSecCode.Contains("\"LegacyTrait_\"", StringComparison.Ordinal) &&
                   !rulesSecCode.Contains("\"LegacyTrait_Era\"", StringComparison.Ordinal) &&
                   !rulesSecCode.Contains("LocalEmpire", StringComparison.Ordinal) &&
                   !rulesSecCode.Contains("EffectMapper", StringComparison.Ordinal),
                "CurrentRulesPanel.Sections.cs must match all LegacyTrait_* keys and contain zero LocalEmpire/EffectMapper.");

            (string RelPath, int Cap)[] owned =
            {
                ("src/HumankindArena.CliHost/Panels/PanelInspectorCore.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/InspectionAndMetaToolDefs.cs", 980),
                ("src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs", 980),
                ("src/HumankindLLMBridge/SandboxTooltipEvaluators.cs", 980),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs", 900),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound10DTabsEconomyLuxuriesAndFormulasTests.cs", 980)
            };
            foreach (var (relPath, cap) in owned)
            {
                string full = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing Round 10D file: {relPath}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= cap, $"{relPath} has {lines} lines (cap {cap}).");
            }
        });
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static EmpireCompleteHumanView MakeBaseView(int empireIndex = 1, int turn = 356) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            Turn = turn,
            GameId = "t356-r10d",
            LoadId = "load-r10d",
            BridgeVersion = "0.6.17",
            WorldWidth = 76,
            WorldHeight = 43,
            WorldWrap = true,
            EmpireIndex = empireIndex,
            NumberOfMajorEmpires = 4,
            EmpireName = "Venetians",
            IsAlive = true,
            KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = 0, IsSelf = false, IsAlive = true },
                new() { EmpireIndex = empireIndex, IsSelf = true, IsAlive = true },
                new() { EmpireIndex = 2, IsSelf = false, IsAlive = true },
                new() { EmpireIndex = 3, IsSelf = false, IsAlive = true }
            }
        },
        EraAndCulture = new EraAndCultureState
        {
            CurrentEraIndex = 5,
            CurrentFactionName = "Civilization_Era4_Venetians",
            CurrentFactionLocalizedName = "Venetians"
        },
        Economy = new EconomyAndResourcesState
        {
            MoneyStock = 5000f,
            MoneyStockExact = 5000m,
            MoneyNet = 100f,
            MoneyNetExact = 100m,
            InfluenceStock = 500f,
            InfluenceNet = 50f,
            ResearchNet = 400f,
            CityCap = 10,
            CityCountingTowardCap = 2
        }
    };

    private static ToolProcessOutcome CallViewPanel(EmpireCompleteHumanView view, string tab, string? targetId)
    {
        var spec = TurnToolCatalog.AllSpecs["view_panel"];
        var ctx = new ToolSessionContext(view.Meta.Turn, view.Meta.EmpireIndex, new ArenaMatchConfig(), null!, new ManualRepository(), null!);
        var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["tab"] = tab };
        if (targetId != null)
            args["targetId"] = targetId;
        var call = new LlmToolCall { Id = "r10d-read", Name = "view_panel", ArgumentsJson = JsonSerializer.Serialize(args) };
        return new InspectionAndMetaToolHandler()
            .ExecuteAsync(ctx, call, spec, args, view, CancellationToken.None)
            .GetAwaiter()
            .GetResult();
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                Directory.Exists(Path.Combine(dir.FullName, "manuals")))
            {
                return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Run unit-test from a build inside its source checkout.");
    }

    private static string StripCSharpComments(string source)
    {
        var sb = new StringBuilder(source.Length);
        int i = 0;
        while (i < source.Length)
        {
            char c = source[i];
            if (c == '@' && i + 1 < source.Length && source[i + 1] == '"')
            {
                sb.Append(c).Append('"');
                i += 2;
                while (i < source.Length)
                {
                    sb.Append(source[i]);
                    if (source[i] == '"')
                    {
                        if (i + 1 < source.Length && source[i + 1] == '"')
                        {
                            sb.Append('"');
                            i += 2;
                            continue;
                        }
                        i++;
                        break;
                    }
                    i++;
                }
                continue;
            }
            if (c == '"' || c == '\'')
            {
                char quote = c;
                sb.Append(c);
                i++;
                while (i < source.Length)
                {
                    sb.Append(source[i]);
                    if (source[i] == '\\' && i + 1 < source.Length)
                    {
                        sb.Append(source[i + 1]);
                        i += 2;
                        continue;
                    }
                    if (source[i] == quote)
                    {
                        i++;
                        break;
                    }
                    i++;
                }
                continue;
            }
            if (c == '/' && i + 1 < source.Length && source[i + 1] == '/')
            {
                i += 2;
                while (i < source.Length && source[i] != '\n') i++;
                continue;
            }
            if (c == '/' && i + 1 < source.Length && source[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/')) i++;
                i = Math.Min(source.Length, i + 2);
                continue;
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }
}
