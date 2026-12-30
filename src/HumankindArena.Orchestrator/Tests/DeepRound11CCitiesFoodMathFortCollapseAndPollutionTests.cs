using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class DeepRound11CCitiesFoodMathFortCollapseAndPollutionTests
{
    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR11C-1: FormatFoodReconciliationSuffix uses exact CityReadings decimals & MilitaryConsumptionExact without float precision drift", () =>
        {
            // (a) Exact decimals reconcile cleanly to ArmyFoodUpkeep only (no phantom OtherFoodMods from float noise)
            var assur = new SettlementCompleteState
            {
                SettlementGuid = 818UL,
                Name = "Aššur",
                Status = "City",
                FoodProduced = 1523.4561f,
                PopulationConsumption = -1700.5428f,
                GrowthNet = -240.0869f,
                LiveMeasures = new SettlementLiveMeasuresDto
                {
                    ExactYields = new CityYieldsExactDto
                    {
                        FoodProduced = 1523.456m,
                        PopulationConsumption = -1700.543m
                    },
                    Growth = new CityGrowthDto
                    {
                        Stock = 20m,
                        Limit = 100m,
                        Net = -240.087m,
                        Gain = 0m,
                        Loss = -145.2m,
                        GainOrLoss = -145.2m
                    },
                    MilitaryConsumption = 63.0001f,
                    MilitaryConsumptionExact = 63m
                }
            };

            string exactRec = EnginePanelInspector.FormatFoodReconciliationSuffix(assur, totalArmiesPopulation: 14);
            Assert(exactRec == ", ArmyFoodUpkeep=`-63.0` (EmpireArmiesPop=`14`)" &&
                   !exactRec.Contains("OtherFoodMods=", StringComparison.Ordinal),
                $"Exact decimal food inputs must not emit phantom float-drift OtherFoodMods. Got: '{exactRec}'");

            // (b) Exact MilitaryConsumptionExact + genuine non-zero OtherFoodMods split cleanly
            assur.LiveMeasures.MilitaryConsumptionExact = 42.375m;
            assur.LiveMeasures.MilitaryConsumption = 42.3751f;
            string splitRec = EnginePanelInspector.FormatFoodReconciliationSuffix(assur, totalArmiesPopulation: 14);
            Assert(splitRec.Contains("ArmyFoodUpkeep=`-42.375` (EmpireArmiesPop=`14`)", StringComparison.Ordinal) &&
                   splitRec.Contains("OtherFoodMods=`-20.625`", StringComparison.Ordinal),
                $"Exact split must preserve decimal MilitaryConsumptionExact and OtherFoodMods. Got: '{splitRec}'");

            // (c) Native MilitaryConsumptionExact == 0m with zero residual emits nothing (never UnallocatedFoodMods=0.0 or stale float fallback)
            assur.LiveMeasures.Growth.Net = -177.087m;
            assur.LiveMeasures.MilitaryConsumptionExact = 0m;
            assur.LiveMeasures.MilitaryConsumption = 9.5f;
            string zeroRec = EnginePanelInspector.FormatFoodReconciliationSuffix(assur, totalArmiesPopulation: 14);
            Assert(zeroRec == string.Empty,
                $"Zero residual with exact 0m MilitaryConsumptionExact must emit empty string. Got: '{zeroRec}'");

            // (d) Legacy float-only fallback still works when MilitaryConsumptionExact is null
            var legacy = new SettlementCompleteState
            {
                SettlementGuid = 819UL,
                Name = "Nineveh",
                Status = "City",
                FoodProduced = 200f,
                PopulationConsumption = -150f,
                GrowthNet = 38.8f,
                LiveMeasures = new SettlementLiveMeasuresDto { MilitaryConsumption = 11.2f }
            };
            string legacyRec = EnginePanelInspector.FormatFoodReconciliationSuffix(legacy, totalArmiesPopulation: 3);
            Assert(legacyRec == ", ArmyFoodUpkeep=`-11.2` (EmpireArmiesPop=`3`)",
                $"Legacy float MilitaryConsumption fallback mismatch. Got: '{legacyRec}'");
        });

        runTest("DeepR11C-2: GrowthForecast clarifies StockDelta vs EngineNetFoodGrowth curve delta and zero-loss mild-deficit deadband without false noise", () =>
        {
            var view = BuildBaseCityView();
            var city = view.Settlements[0];
            var manuals = new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"));

            // (a) Live T356 Aššur curve divergence: GrowthNet=-240.087/t vs StockDelta=-145.2/t
            city.GrowthNet = -240.087f;
            city.GrowthStock = 20f;
            city.GrowthLimit = 100f;
            city.LiveMeasures = new SettlementLiveMeasuresDto
            {
                ExactYields = new CityYieldsExactDto
                {
                    FoodProduced = 1523.456m,
                    PopulationConsumption = -1700.543m,
                    Population = 30m,
                    PopulationLimit = 28m
                },
                Growth = new CityGrowthDto
                {
                    Stock = 20m,
                    Limit = 100m,
                    Net = -240.087m,
                    Gain = 0m,
                    Loss = -145.2m,
                    GainOrLoss = -145.2m
                },
                MilitaryConsumptionExact = 63m
            };

            string fullCurve = EnginePanelInspector.InspectPanel(view, "cities", "818");
            string summaryCurve = EnginePanelInspector.InspectPanel(view, "cities", "summary");
            var (promptCurve, _) = TurnPromptAssembler.Assemble(view, manuals);
            const string expectedCurve = "StockDelta=`-145.2/t` (engine growth curve from GrowthNet=-240.087/t)";
            Assert(fullCurve.Contains("EngineNetFoodGrowth=`-240.087/t`", StringComparison.Ordinal) &&
                   fullCurve.Contains(expectedCurve, StringComparison.Ordinal) &&
                   fullCurve.Contains("~`1`t to `-1` Pop loss", StringComparison.Ordinal) &&
                   summaryCurve.Contains(expectedCurve, StringComparison.Ordinal) &&
                   promptCurve.Contains(expectedCurve, StringComparison.Ordinal),
                $"Engine growth curve delta must be clarified across full cities panel, summary, and [L2.4] prompt.\nFull:\n{fullCurve}\nSummary:\n{summaryCurve}");

            // (b) Mild-deficit deadband: GrowthNet=-3.25/t with StockDelta=0/t
            city.GrowthNet = -3.25f;
            city.LiveMeasures.Growth = new CityGrowthDto
            {
                Stock = 15m,
                Limit = 100m,
                Net = -3.25m,
                Gain = 0m,
                Loss = 0m,
                GainOrLoss = 0m
            };
            string fullDeadband = EnginePanelInspector.InspectPanel(view, "cities", "818");
            Assert(fullDeadband.Contains("StockDelta=`0/t` (GrowthLoss=0: mild deficit below starvation curve — stock flat, no pop loss)", StringComparison.Ordinal) &&
                   fullDeadband.Contains("FOOD DEFICIT (GrowthLoss=0: mild deficit below starvation curve — stock flat, no pop loss)", StringComparison.Ordinal) &&
                   !fullDeadband.Contains("engine growth curve", StringComparison.Ordinal) &&
                   !fullDeadband.Contains("STARVING / LOSING POP", StringComparison.Ordinal),
                $"Zero-loss mild-deficit curve must emit GrowthLoss=0 clarification without starving alert.\nFull:\n{fullDeadband}");

            // (c) Small sub-1 difference (< 1m) emits clean StockDelta without curve prose
            city.GrowthNet = -12.4f;
            city.LiveMeasures.Growth = new CityGrowthDto
            {
                Stock = 25m,
                Limit = 100m,
                Net = -12.4m,
                Gain = 0m,
                Loss = -12m,
                GainOrLoss = -12m
            };
            string fullLinear = EnginePanelInspector.InspectPanel(view, "cities", "818");
            Assert(fullLinear.Contains("StockDelta=`-12/t`", StringComparison.Ordinal) &&
                   !fullLinear.Contains("(engine growth curve", StringComparison.Ordinal) &&
                   !fullLinear.Contains("GrowthLoss=0: mild deficit", StringComparison.Ordinal),
                $"Sub-1 difference between GrowthNet and StockDelta must stay uncluttered.\nFull:\n{fullLinear}");
        });

        runTest("DeepR11C-3: Compact cities summary surfaces concise MilFood=-X from MilitaryConsumptionExact/fallback while omitting zero and null", () =>
        {
            var view = BuildBaseCityView();
            view.Settlements = new List<SettlementCompleteState>
            {
                MakeSummaryCity(818UL, "Aššur", new SettlementLiveMeasuresDto { MilitaryConsumptionExact = 63.25m, MilitaryConsumption = 63.2501f }),
                MakeSummaryCity(819UL, "Nineveh", new SettlementLiveMeasuresDto { MilitaryConsumptionExact = null, MilitaryConsumption = 12.5f }),
                MakeSummaryCity(820UL, "Babylon", new SettlementLiveMeasuresDto { MilitaryConsumptionExact = 0m, MilitaryConsumption = 9f }),
                MakeSummaryCity(821UL, "Ur", null)
            };

            string summary = EnginePanelInspector.InspectPanel(view, "cities", "summary");
            string fullOverview = EnginePanelInspector.InspectPanel(view, "cities", "full:overview");
            foreach (string rendered in new[] { summary, fullOverview })
            {
                string[] lines = rendered.Split('\n');
                string assurYield = FindCityYieldLine(lines, "Aššur");
                string ninevehYield = FindCityYieldLine(lines, "Nineveh");
                string babylonYield = FindCityYieldLine(lines, "Babylon");
                string urYield = FindCityYieldLine(lines, "Ur");
                Assert(assurYield.Contains("[MilFood=-63.25]", StringComparison.Ordinal) &&
                       ninevehYield.Contains("[MilFood=-12.5]", StringComparison.Ordinal) &&
                       !babylonYield.Contains("MilFood=", StringComparison.Ordinal) &&
                       !urYield.Contains("MilFood=", StringComparison.Ordinal),
                    $"Compact summary MilFood rendering mismatch.\nAššur: {assurYield}\nNineveh: {ninevehYield}\nBabylon: {babylonYield}\nUr: {urYield}");
            }
        });

        runTest("DeepR11C-4: FormatDistrictStatusAlertLine collapses >=4 healthy FortificationLevel=5 extensions (<2KB vs 6KB), keeps damaged/inactive/unusual outliers explicit, and preserves <4 verbatim", () =>
        {
            var city = new SettlementCompleteState { SettlementGuid = 818UL, Name = "Aššur", Status = "City" };
            for (int i = 0; i < 96; i++)
            {
                city.Districts.Add(new DistrictCompleteState
                {
                    DistrictGuid = 1000UL + (ulong)i,
                    DefinitionName = i % 2 == 0 ? "Extension_Base_Food" : "Extension_Base_Industry",
                    LocalizedName = i % 2 == 0 ? "Farmers Quarter" : "Makers Quarter",
                    DistrictType = "Extension",
                    Status = "Built",
                    Column = 30 + (i % 20),
                    Row = 10 + (i / 20),
                    HealthRatio = 1f,
                    InactiveFlags = "None",
                    FortificationLevel = 5
                });
            }
            // Damaged outlier
            city.Districts.Add(new DistrictCompleteState
            {
                DistrictGuid = 2001UL,
                DefinitionName = "Extension_Base_Science",
                LocalizedName = "Research Quarter",
                DistrictType = "Extension",
                Status = "Built",
                Column = 12,
                Row = 8,
                HealthRatio = 0.45f,
                InactiveFlags = "None",
                FortificationLevel = 5
            });
            // Inactive/ransacked outlier
            city.Districts.Add(new DistrictCompleteState
            {
                DistrictGuid = 2002UL,
                DefinitionName = "Extension_Base_Money",
                LocalizedName = "Market Quarter",
                DistrictType = "Extension",
                Status = "Ransacked",
                Column = 13,
                Row = 9,
                HealthRatio = 1f,
                InactiveFlags = "Ransacked",
                FortificationLevel = 5
            });
            // 2 healthy Garrisons at unusual FortificationLevel=15 (< 4 -> kept individual!)
            city.Districts.Add(new DistrictCompleteState
            {
                DistrictGuid = 2003UL,
                DefinitionName = "Extension_Base_Military",
                LocalizedName = "Garrison",
                DistrictType = "Extension",
                Status = "Built",
                Column = 14,
                Row = 10,
                HealthRatio = 1f,
                InactiveFlags = "None",
                FortificationLevel = 15
            });
            city.Districts.Add(new DistrictCompleteState
            {
                DistrictGuid = 2004UL,
                DefinitionName = "Extension_Base_Military",
                LocalizedName = "Garrison",
                DistrictType = "Extension",
                Status = "Built",
                Column = 15,
                Row = 11,
                HealthRatio = 1f,
                InactiveFlags = "None",
                FortificationLevel = 15
            });

            string collapsed = EnginePanelInspector.FormatDistrictStatusAlertLine(city);
            string sciLbl = OfficialEnglishLocalization.FormatDefinitionLabel("Research Quarter", "Extension_Base_Science");
            string monLbl = OfficialEnglishLocalization.FormatDefinitionLabel("Market Quarter", "Extension_Base_Money");
            string garLbl = OfficialEnglishLocalization.FormatDefinitionLabel("Garrison", "Extension_Base_Military");
            Assert(collapsed.Length < 1024 &&
                   collapsed.Contains("96 healthy extensions at FortificationLevel=5 (100% HP)", StringComparison.Ordinal) &&
                   collapsed.Contains($"(12,8) {sciLbl}: HealthRatio=`45%`, FortificationLevel=`5`", StringComparison.Ordinal) &&
                   collapsed.Contains($"(13,9) {monLbl}: InactiveFlags=`Ransacked`, Status=`Ransacked`, FortificationLevel=`5`", StringComparison.Ordinal) &&
                   collapsed.Contains($"(14,10) {garLbl}: FortificationLevel=`15`", StringComparison.Ordinal) &&
                   collapsed.Contains($"(15,11) {garLbl}: FortificationLevel=`15`", StringComparison.Ordinal) &&
                   !collapsed.Contains("(30,10)", StringComparison.Ordinal),
                $"100-district alert must collapse 96 healthy Fort=5 extensions cleanly while preserving outliers and <4 non-baseline buckets.\nLen={collapsed.Length}\nLine={collapsed}");

            // Unobserved HealthRatio (null) on >=4 healthy Fort=5 extensions must NOT fabricate "(100% HP)"
            var nullHpCity = new SettlementCompleteState { SettlementGuid = 819UL, Name = "Lagash", Status = "City" };
            for (int i = 0; i < 5; i++)
            {
                nullHpCity.Districts.Add(new DistrictCompleteState
                {
                    DistrictGuid = 3000UL + (ulong)i,
                    DefinitionName = "Extension_Base_Food",
                    LocalizedName = "Farmers Quarter",
                    DistrictType = "Extension",
                    Column = 5 + i,
                    Row = 5,
                    HealthRatio = null,
                    InactiveFlags = null,
                    FortificationLevel = 5
                });
            }
            string nullHpAlert = EnginePanelInspector.FormatDistrictStatusAlertLine(nullHpCity);
            Assert(nullHpAlert.Contains("5 healthy extensions at FortificationLevel=5", StringComparison.Ordinal) &&
                   !nullHpAlert.Contains("(100% HP)", StringComparison.Ordinal),
                $"Null HealthRatio must not fabricate '(100% HP)'. Got: '{nullHpAlert}'");

            // Small early-game city (< 4 healthy Fort=5 extensions) stays 100% verbatim per-district
            var smallCity = new SettlementCompleteState { SettlementGuid = 820UL, Name = "Eridu", Status = "City" };
            for (int i = 0; i < 3; i++)
            {
                smallCity.Districts.Add(new DistrictCompleteState
                {
                    DistrictGuid = 4000UL + (ulong)i,
                    DefinitionName = "Extension_Base_Food",
                    LocalizedName = "Farmers Quarter",
                    DistrictType = "Extension",
                    Column = 2 + i,
                    Row = 3,
                    HealthRatio = 1f,
                    InactiveFlags = "None",
                    FortificationLevel = 5
                });
            }
            string smallAlert = EnginePanelInspector.FormatDistrictStatusAlertLine(smallCity);
            string foodLbl = OfficialEnglishLocalization.FormatDefinitionLabel("Farmers Quarter", "Extension_Base_Food");
            Assert(smallAlert.Contains($"(2,3) {foodLbl}: FortificationLevel=`5`", StringComparison.Ordinal) &&
                   smallAlert.Contains($"(3,3) {foodLbl}: FortificationLevel=`5`", StringComparison.Ordinal) &&
                   smallAlert.Contains($"(4,3) {foodLbl}: FortificationLevel=`5`", StringComparison.Ordinal) &&
                   !smallAlert.Contains("healthy extensions at FortificationLevel=", StringComparison.Ordinal),
                $"Cities with <4 healthy fortified extensions must stay verbatim per-district. Got: '{smallAlert}'");

            // Completely unfortified healthy city returns empty
            var quietCity = new SettlementCompleteState
            {
                SettlementGuid = 821UL,
                Name = "Kish",
                Status = "City",
                Districts = new List<DistrictCompleteState>
                {
                    new() { DistrictType = "Extension", DefinitionName = "Extension_Base_Food", HealthRatio = 1f, InactiveFlags = "None", FortificationLevel = 0 }
                }
            };
            Assert(EnginePanelInspector.FormatDistrictStatusAlertLine(quietCity) == string.Empty,
                "Healthy unfortified city must emit empty district alert line.");
        });

        runTest("DeepR11C-5: IsPollutionDisabledInMatch suppresses dead per-city Pollution lines when disabled while keeping enabled, unknown/null, and seat-mismatched matches intact", () =>
        {
            var view = BuildBaseCityView();
            var city = view.Settlements[0];
            city.Yields.Pollution = 18.5f;
            city.PollutionBreakdownAvailable = false;
            city.PollutionBreakdownTerritories = new List<int> { 3 };
            city.PollutionBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Effect_Infrastructure_Industry_Family01_04", Gain = 18.5f, GainExact = 18.5m }
            };

            // (a) Economy.PollutionEnabled == false suppresses City Pollution, Pollution Breakdown, incomplete note, and summary Poll=
            view.Economy.PollutionEnabled = false;
            view.LateSocietyEconomy = null;
            Assert(EnginePanelInspector.IsPollutionDisabledInMatch(view),
                "Economy.PollutionEnabled == false must report pollution disabled.");
            string fullDisabledA = EnginePanelInspector.InspectPanel(view, "cities", "818");
            string summaryDisabledA = EnginePanelInspector.InspectPanel(view, "cities", "summary");
            Assert(!fullDisabledA.Contains("City Pollution", StringComparison.Ordinal) &&
                   !fullDisabledA.Contains("Pollution Breakdown", StringComparison.Ordinal) &&
                   !fullDisabledA.Contains("Pollution breakdown incomplete", StringComparison.Ordinal) &&
                   !summaryDisabledA.Contains("Poll=", StringComparison.Ordinal),
                $"Disabled pollution via Economy.PollutionEnabled=false must suppress per-city pollution lines.\nFull:\n{fullDisabledA}\nSummary:\n{summaryDisabledA}");

            // (b) LateSocietyEconomy.ClimateAndTimeline.IsPollutionDisabled == true (seat-matched) also suppresses cleanly
            view.Economy.PollutionEnabled = null;
            view.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = view.Meta.EmpireIndex,
                ClimateAndTimeline = new ClimateAndTimelineDto { IsPollutionDisabled = true }
            };
            Assert(EnginePanelInspector.IsPollutionDisabledInMatch(view),
                "Seat-matched ClimateAndTimeline.IsPollutionDisabled == true must report pollution disabled.");
            string fullDisabledB = EnginePanelInspector.InspectPanel(view, "cities", "818");
            string summaryDisabledB = EnginePanelInspector.InspectPanel(view, "cities", "summary");
            Assert(!fullDisabledB.Contains("City Pollution", StringComparison.Ordinal) &&
                   !fullDisabledB.Contains("Pollution Breakdown", StringComparison.Ordinal) &&
                   !summaryDisabledB.Contains("Poll=", StringComparison.Ordinal),
                $"Disabled pollution via LateSocietyEconomy.IsPollutionDisabled=true must suppress per-city pollution lines.\nFull:\n{fullDisabledB}");

            // (c) Seat mismatch on LateSocietyEconomy must NOT falsely disable pollution
            view.LateSocietyEconomy.ViewerEmpireIndex = 3;
            Assert(!EnginePanelInspector.IsPollutionDisabledInMatch(view),
                "Seat-mismatched LateSocietyEconomy must not disable viewer pollution display.");

            // (d) PollutionEnabled == true keeps per-city pollution lines verbatim
            view.Economy.PollutionEnabled = true;
            view.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = view.Meta.EmpireIndex,
                ClimateAndTimeline = new ClimateAndTimelineDto { IsPollutionDisabled = false }
            };
            Assert(!EnginePanelInspector.IsPollutionDisabledInMatch(view),
                "Enabled pollution must return false from IsPollutionDisabledInMatch.");
            string fullEnabled = EnginePanelInspector.InspectPanel(view, "cities", "818");
            string summaryEnabled = EnginePanelInspector.InspectPanel(view, "cities", "summary");
            Assert(fullEnabled.Contains("- **City Pollution**: Net=`+18.5/t`", StringComparison.Ordinal) &&
                   fullEnabled.Contains("- **Pollution Breakdown (Engine Native Modifiers)**:", StringComparison.Ordinal) &&
                   fullEnabled.Contains("Pollution breakdown incomplete.", StringComparison.Ordinal) &&
                   summaryEnabled.Contains("Poll=`+18.5/t`", StringComparison.Ordinal),
                $"Enabled pollution match must keep all per-city pollution lines verbatim.\nFull:\n{fullEnabled}\nSummary:\n{summaryEnabled}");

            // (e) Unknown / null flags fail open (keep per-city pollution lines verbatim)
            view.Economy.PollutionEnabled = null;
            view.LateSocietyEconomy = null;
            Assert(!EnginePanelInspector.IsPollutionDisabledInMatch(view) &&
                   !EnginePanelInspector.IsPollutionDisabledInMatch(null),
                "Unknown/null pollution flags must fail open (false).");
            string fullUnknown = EnginePanelInspector.InspectPanel(view, "cities", "818");
            string summaryUnknown = EnginePanelInspector.InspectPanel(view, "cities", "summary");
            Assert(fullUnknown.Contains("- **City Pollution**: Net=`+18.5/t`", StringComparison.Ordinal) &&
                   fullUnknown.Contains("- **Pollution Breakdown (Engine Native Modifiers)**:", StringComparison.Ordinal) &&
                   summaryUnknown.Contains("Poll=`+18.5/t`", StringComparison.Ordinal),
                $"Unknown/null pollution flags must preserve per-city pollution lines verbatim.\nFull:\n{fullUnknown}");
        });

        runTest("DeepR11C-6: Manual 02 StockDelta starvation parity (<= 900 chars/line) and strict Round 11C file line caps", () =>
        {
            string root = FindRepoRoot();
            string m02Path = Path.Combine(root, "manuals", "02_settlements_districts_and_economy.md");
            string m02 = File.ReadAllText(m02Path);
            string[] m02Lines = File.ReadAllLines(m02Path);
            int maxLineLen = m02Lines.Length == 0 ? 0 : m02Lines.Max(l => l.Length);

            Assert(m02.Length > 16_000, $"manuals/02 must remain > 16,000 chars (got {m02.Length}).");
            Assert(maxLineLen <= 900, $"manuals/02 exceeded 900 chars/line (max={maxLineLen}).");
            Assert(!m02.Contains("GrowthStock + GrowthNet < 0", StringComparison.Ordinal) &&
                   !m02.Contains("GrowthStock + EngineNetFoodGrowth < 0", StringComparison.Ordinal) &&
                   m02.Contains("GrowthStock + StockDelta < 0", StringComparison.Ordinal) &&
                   m02.Contains("TurnEndPass_CollectGrowth", StringComparison.Ordinal) &&
                   m02.Contains("new GrowthStock = (GrowthStock + StockDelta) + GrowthLimit", StringComparison.Ordinal) &&
                   m02.Contains("new GrowthStock = (GrowthStock + GrowthNet) + GrowthLimit", StringComparison.Ordinal) &&
                   m02.Contains("**Starvation shed order**: over-cap citizens (`Pop > PopCap`) are always shed **first**", StringComparison.Ordinal),
                "manuals/02 must use GrowthStock + StockDelta < 0 matching TurnEndPass_CollectGrowth while keeping existing regression anchors intact.");

            foreach (var (relPath, cap) in new[]
                     {
                         ("src/HumankindArena.CliHost/Panels/SettlementPanels.cs", 970),
                         ("src/HumankindArena.CliHost/Panels/SettlementDynamics.cs", 980),
                         ("src/HumankindArena.CliHost/Panels/PanelInspectorCore.cs", 980),
                         ("src/HumankindArena.Orchestrator/Tests/DeepRound11CCitiesFoodMathFortCollapseAndPollutionTests.cs", 980)
                     })
            {
                string fullPath = Path.Combine(root, relPath);
                Assert(File.Exists(fullPath), $"Missing Round 11C file: {relPath}");
                int lines = File.ReadAllLines(fullPath).Length;
                Assert(lines > 0 && lines <= cap, $"{relPath} exceeded line cap {cap} ({lines} lines).");
            }
        });
    }

    private static EmpireCompleteHumanView BuildBaseCityView() => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            BridgeVersion = "0.6.17",
            GameId = "game-r11c",
            LoadId = "load-r11c",
            SandboxFrame = 3560,
            Turn = 356,
            WorldWidth = 80,
            WorldHeight = 50,
            EmpireIndex = 0,
            EmpireName = "Assyrians",
            IsAlive = true
        },
        EraAndCulture = new EraAndCultureState
        {
            CurrentEraIndex = 6,
            CurrentFactionName = "Civilization_Era6_Turks",
            CurrentFactionLocalizedName = "Turks"
        },
        Economy = new EconomyAndResourcesState
        {
            CityCap = 6,
            CityCountingTowardCap = 4,
            MoneyStock = 12000f,
            InfluenceStock = 5000f,
            PublicOrderCrisisThreshold = 30f,
            PublicOrderEcstaticThreshold = 90f
        },
        Settlements = new List<SettlementCompleteState>
        {
            new()
            {
                SettlementGuid = 818UL,
                Name = "Aššur",
                Status = "City",
                IsCapital = true,
                IsAbleToProduce = true,
                MainTerritoryIndex = 3,
                Population = 30f,
                PopulationLimit = 28f,
                StabilityCurrent = 95f,
                StabilityTarget = 100f,
                CurrentPublicOrderState = "Jubilation",
                TargetPublicOrderState = "Jubilation",
                Fortification = 50f,
                Yields = new FimsDto { Food = 1523.456f, Industry = 420f, Money = 310f, Science = 290f, Faith = 25f, Influence = 40f }
            }
        }
    };

    private static SettlementCompleteState MakeSummaryCity(ulong guid, string name, SettlementLiveMeasuresDto? live) => new()
    {
        SettlementGuid = guid,
        Name = name,
        Status = "City",
        IsAbleToProduce = true,
        MainTerritoryIndex = 3,
        Population = 20f,
        PopulationLimit = 22f,
        GrowthStock = 40f,
        GrowthLimit = 100f,
        GrowthNet = 15f,
        StabilityCurrent = 85f,
        StabilityTarget = 90f,
        CurrentPublicOrderState = "Contentment",
        TargetPublicOrderState = "Contentment",
        Yields = new FimsDto { Industry = 150f, Money = 100f, Science = 120f, Faith = 10f },
        LiveMeasures = live
    };

    private static string FindCityYieldLine(string[] lines, string cityName)
    {
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].Contains($"### {cityName} ", StringComparison.Ordinal))
            {
                for (int j = i + 1; j < Math.Min(lines.Length, i + 6); j++)
                {
                    if (lines[j].Contains("**Yields & Growth**", StringComparison.Ordinal))
                        return lines[j];
                }
            }
        }
        return string.Empty;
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

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
