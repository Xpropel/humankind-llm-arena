using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class DeepRound18BEffectHumanizerAndLabelsTests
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

    private static EmpireCompleteHumanView BuildBaseView(int seat = 0, int turn = 320) =>
        new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r18b",
                LoadId = "load-r18b",
                SandboxFrame = 3200,
                Turn = turn,
                WorldWidth = 60,
                WorldHeight = 36,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = "Assyrians",
                NumberOfMajorEmpires = 4,
                IsAlive = true
            }
        };

    public static void Run(ref int passed, ref int failed)
    {
        int localPassed = 0;
        int localFailed = 0;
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
        passed += localPassed;
        failed += localFailed;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR18B-1: Effect_EmpireBonus_* resolves live bundle titles & clean offline PascalCase fallbacks while preserving Exploitation_Resource11, EndGame_*, and SatelliteCityBonuses*", () =>
        {
            var emptyEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var sampleEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["%Luxury11Title"] = "Salt",
                ["%Effect_EmpireBonus_ContainerShipTitle"] = "Container Shipping",
                ["%Effect_EmpireBonus_ManhattanProjectTitle"] = "Scientific Prestige",
                ["%Effect_EmpireBonus_Strategic04_CoalAccessTitle"] = "Coal Generators",
                ["%Effect_EmpireBonus_Strategic07_AluminiumAccessTitle"] = "Aluminium Smelting",
                ["%Effect_EmpireBonus_Strategic08_UraniumAccessTitle"] = "Uranium Radioisotopes",
                ["%Effect_EmpireBonus_CivilComputerTitle"] = "Volunteer Computing",
                ["%Effect_EmpireBonus_CheapOceanTradeUpkeepTitle"] = "Trade Winds",
                ["%Effect_EmpireBonus_Culture_PerPopulation01Title"] = "Online Encyclopedia",
                ["%Effect_EmpireBonus_PublicOrder_PerPopulation01Title"] = "Video Games"
            };

            // (a) Deterministic injected bundle lookup
            Assert(OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_ContainerShip", sampleEn) == "Container Shipping (Effect_EmpireBonus_ContainerShip)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_ManhattanProject", sampleEn) == "Scientific Prestige (Effect_EmpireBonus_ManhattanProject)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_Strategic04_CoalAccess", sampleEn) == "Coal Generators (Effect_EmpireBonus_Strategic04_CoalAccess)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_Strategic07_AluminiumAccess", sampleEn) == "Aluminium Smelting (Effect_EmpireBonus_Strategic07_AluminiumAccess)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_Strategic08_UraniumAccess", sampleEn) == "Uranium Radioisotopes (Effect_EmpireBonus_Strategic08_UraniumAccess)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_CivilComputer", sampleEn) == "Volunteer Computing (Effect_EmpireBonus_CivilComputer)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_CheapOceanTradeUpkeep", sampleEn) == "Trade Winds (Effect_EmpireBonus_CheapOceanTradeUpkeep)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_Culture_PerPopulation01", sampleEn) == "Online Encyclopedia (Effect_EmpireBonus_Culture_PerPopulation01)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_PublicOrder_PerPopulation01", sampleEn) == "Video Games (Effect_EmpireBonus_PublicOrder_PerPopulation01)",
                "Effect_EmpireBonus_* injected bundle resolution mismatch.");

            // (b) Deterministic offline PascalCase fallbacks
            string ideoOffline = OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_IdeologicalConsensus_Economy_Collectivism", emptyEn);
            string coalOffline = OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_Strategic04_CoalAccess", emptyEn);
            string prehistOffline = OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_PrehistoricalFoodBonus", emptyEn);
            string containerOffline = OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_ContainerShip", emptyEn);
            Assert(ideoOffline == "Ideological Consensus: Economy Collectivism (Effect_EmpireBonus_IdeologicalConsensus_Economy_Collectivism)" &&
                   coalOffline == "Coal Access (Effect_EmpireBonus_Strategic04_CoalAccess)" &&
                   prehistOffline == "Prehistorical Food Bonus (Effect_EmpireBonus_PrehistoricalFoodBonus)" &&
                   containerOffline == "Container Ship (Effect_EmpireBonus_ContainerShip)",
                $"Effect_EmpireBonus_* offline fallback mismatch: ideo='{ideoOffline}', coal='{coalOffline}', prehist='{prehistOffline}', container='{containerOffline}'.");

            // (c) Specific branches remain 100% preserved (Exploitation_Resource11, EndGame_*, SatelliteCityBonuses*)
            string saltExp = OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_Exploitation_Resource11", sampleEn);
            string endGame = OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_EndGame_PsychicPowers", emptyEn);
            string sat3 = OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_SatelliteCityBonuses3", emptyEn);
            Assert(saltExp == "Salt Bonus (Effect_EmpireBonus_Exploitation_Resource11)" &&
                   endGame == "Endgame Bonus: Psychic Powers (Effect_EmpireBonus_EndGame_PsychicPowers)" &&
                   sat3 == "Satellite City Bonuses L3 (Effect_EmpireBonus_SatelliteCityBonuses3)",
                $"Existing specific Effect_EmpireBonus_* branches regressed: salt='{saltExp}', endGame='{endGame}', sat3='{sat3}'.");

            // (d) Live AssetBundle verification when installed on host
            bool hasLiveBundle = !string.IsNullOrWhiteSpace(OfficialEnglishLocalization.TryResolveExactEnKey("%Effect_EmpireBonus_ContainerShipTitle"));
            if (hasLiveBundle)
            {
                Assert(EnginePanelInspector.FormatBreakdownModifierLabel("Effect_EmpireBonus_ContainerShip") == "Container Shipping (Effect_EmpireBonus_ContainerShip)" &&
                       EnginePanelInspector.FormatBreakdownModifierLabel("Effect_EmpireBonus_ManhattanProject") == "Scientific Prestige (Effect_EmpireBonus_ManhattanProject)" &&
                       EnginePanelInspector.FormatBreakdownModifierLabel("Effect_EmpireBonus_Strategic04_CoalAccess") == "Coal Generators (Effect_EmpireBonus_Strategic04_CoalAccess)" &&
                       EnginePanelInspector.FormatBreakdownModifierLabel("Effect_EmpireBonus_Exploitation_Resource11") == "Salt Bonus (Effect_EmpireBonus_Exploitation_Resource11)",
                    "Live AssetBundle Effect_EmpireBonus_* resolution failed.");
            }
        });

        runTest("DeepR18B-2: GameEffect_Status_* and GameEffect_City* resolve live titles & offline fallbacks while preserving Overpopulation Penalty and Capital City verbatim", () =>
        {
            var emptyEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var sampleEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["%GameEffect_Status_Settlement_Victorious"] = "Victorious City",
                ["%GameEffect_Status_Settlement_Procession"] = "Procession",
                ["%GameEffect_CityFlags_Besieged"] = "Besieged City",
                ["%Status_Settlement_CustomFestivalTitle"] = "Grand Festival"
            };

            // (a) Injected bundle resolution (direct %GameEffect_* and %Status_*Title fallback)
            Assert(OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("GameEffect_Status_Settlement_Victorious", sampleEn) == "Victorious City (GameEffect_Status_Settlement_Victorious)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("GameEffect_Status_Settlement_Procession", sampleEn) == "Procession (GameEffect_Status_Settlement_Procession)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("GameEffect_CityFlags_Besieged", sampleEn) == "Besieged City (GameEffect_CityFlags_Besieged)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("GameEffect_Status_Settlement_CustomFestival", sampleEn) == "Grand Festival (GameEffect_Status_Settlement_CustomFestival)",
                "GameEffect_Status_* / GameEffect_CityFlags_* injected resolution mismatch.");

            // (b) Offline fallback
            Assert(OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("GameEffect_Status_Settlement_Victorious", emptyEn) == "Victorious (GameEffect_Status_Settlement_Victorious)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("GameEffect_CityFlags_Besieged", emptyEn) == "Besieged (GameEffect_CityFlags_Besieged)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("GameEffect_CityGrowth_Starvation", emptyEn) == "Starvation (GameEffect_CityGrowth_Starvation)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("GameEffect_Settlement_Ransack", emptyEn) == "Ransack (GameEffect_Settlement_Ransack)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("GameEffect_Territory_BorderBonus", emptyEn) == "Border Bonus (GameEffect_Territory_BorderBonus)",
                "GameEffect_* offline fallback mismatch.");

            // (c) Canonical switch entries preserved 100% verbatim regardless of bundle state
            foreach (var dict in new IReadOnlyDictionary<string, string>?[] { emptyEn, sampleEn, null })
            {
                Assert(OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("GameEffect_City_Overpopulated", dict) == "Overpopulation Penalty (GameEffect_City_Overpopulated)" &&
                       OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("GameEffect_CityFlags_Capital", dict) == "Capital City (GameEffect_CityFlags_Capital)",
                    "Canonical GameEffect_City_Overpopulated / GameEffect_CityFlags_Capital regressed.");
            }

            // (d) Live AssetBundle verification when installed on host
            bool hasLiveBundle = !string.IsNullOrWhiteSpace(OfficialEnglishLocalization.TryResolveExactEnKey("%GameEffect_Status_Settlement_Victorious"));
            if (hasLiveBundle)
            {
                Assert(EnginePanelInspector.FormatBreakdownModifierLabel("GameEffect_Status_Settlement_Victorious") == "Victorious City (GameEffect_Status_Settlement_Victorious)" &&
                       EnginePanelInspector.FormatBreakdownModifierLabel("GameEffect_Status_Settlement_Procession") == "Procession (GameEffect_Status_Settlement_Procession)" &&
                       EnginePanelInspector.FormatBreakdownModifierLabel("GameEffect_CityFlags_Besieged") == "Besieged City (GameEffect_CityFlags_Besieged)",
                    "Live AssetBundle GameEffect_Status_* / GameEffect_CityFlags_Besieged resolution failed.");
            }
        });

        runTest("DeepR18B-3: CulturalProximity_Kinship/Tolerance render cleanly across LateSocietyEconomyPanels, LateTelemetryInlineSummaries (zero nested backticks), and CurrentRulesPanel.Sections while preserving unresolved CulturalProximity_Close/Proximity_Close", () =>
        {
            var emptyEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var sampleEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["%CulturalProximity_KinshipTitle"] = "Kinship",
                ["%CulturalProximity_ToleranceTitle"] = "Tolerance"
            };

            // (a) FormatCulturalProximityLabel + breakdown/tag helpers
            Assert(OfficialEnglishLocalization.FormatCulturalProximityLabel("CulturalProximity_Kinship", sampleEn) == "Kinship (`CulturalProximity_Kinship`)" &&
                   OfficialEnglishLocalization.FormatCulturalProximityLabel("CulturalProximity_Tolerance", sampleEn) == "Tolerance (`CulturalProximity_Tolerance`)" &&
                   OfficialEnglishLocalization.FormatCulturalProximityLabel("CulturalProximity_Close", sampleEn) == "`CulturalProximity_Close`" &&
                   OfficialEnglishLocalization.FormatCulturalProximityLabel("Proximity_Close", sampleEn) == "`Proximity_Close`" &&
                   OfficialEnglishLocalization.FormatCulturalProximityLabel("CulturalProximity_Kinship", emptyEn) == "`CulturalProximity_Kinship`" &&
                   OfficialEnglishLocalization.FormatCulturalProximityLabel(null, sampleEn) == "`unknown`" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("CulturalProximity_Kinship", sampleEn) == "Kinship (CulturalProximity_Kinship)" &&
                   OfficialEnglishLocalization.HumanizeSimTag("CulturalProximity_Tolerance", sampleEn) == "Tolerance",
                "FormatCulturalProximityLabel / breakdown / sim-tag formatting mismatch.");

            bool hasLiveBundle = !string.IsNullOrWhiteSpace(OfficialEnglishLocalization.TryResolveExactEnKey("%CulturalProximity_KinshipTitle"));
            var view = BuildBaseView(seat: 0, turn: 320);

            // (b) LateSocietyEconomyPanels.FormatCulturalProximityAndOsmosis
            string socPanel = LateSocietyEconomyPanels.FormatCulturalProximityAndOsmosis(
                view,
                new List<CulturalProximityDto>
                {
                    new() { OtherEmpireIndex = 1, ProximityDefinitionName = "CulturalProximity_Kinship", ProximityValueExact = 0.85m },
                    new() { OtherEmpireIndex = 2, ProximityDefinitionName = "CulturalProximity_Tolerance", ProximityValueExact = 0.5m },
                    new() { OtherEmpireIndex = 3, ProximityDefinitionName = "CulturalProximity_Close", ProximityValueExact = 0.75m }
                },
                null,
                null,
                null);
            Assert(socPanel.Contains("Definition=`CulturalProximity_Close`, Value=`0.75`", StringComparison.Ordinal) &&
                   !socPanel.Contains("``", StringComparison.Ordinal),
                $"LateSocietyEconomyPanels must preserve unresolved CulturalProximity_Close without nested backticks:\n{socPanel}");
            if (hasLiveBundle)
            {
                Assert(socPanel.Contains("Definition=Kinship (`CulturalProximity_Kinship`), Value=`0.85`", StringComparison.Ordinal) &&
                       socPanel.Contains("Definition=Tolerance (`CulturalProximity_Tolerance`), Value=`0.5`", StringComparison.Ordinal),
                    $"LateSocietyEconomyPanels must format live CulturalProximity_Kinship/Tolerance cleanly:\n{socPanel}");
            }

            // (c) LateTelemetryInlineSummaries.FormatDiplomacyLateSummary — zero nested backticks!
            view.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = 0,
                CulturalProximity = new List<CulturalProximityDto>
                {
                    new() { OtherEmpireIndex = 1, ProximityDefinitionName = "CulturalProximity_Kinship", ProximityValueExact = 0.85m },
                    new() { OtherEmpireIndex = 2, ProximityDefinitionName = "CulturalProximity_Tolerance", ProximityValueExact = 0m },
                    new() { OtherEmpireIndex = 3, ProximityDefinitionName = "CulturalProximity_Close", ProximityValueExact = 0.75m }
                }
            };
            string dipKinship = LateTelemetryInlineSummaries.FormatDiplomacyLateSummary(view, 1);
            string dipTolerance = LateTelemetryInlineSummaries.FormatDiplomacyLateSummary(view, 2);
            string dipUnresolved = LateTelemetryInlineSummaries.FormatDiplomacyLateSummary(view, 3);
            Assert(dipUnresolved.Contains("CulturalProximity=`CulturalProximity_Close (0.75)`", StringComparison.Ordinal) &&
                   dipKinship.Count(c => c == '`') == 2 &&
                   dipTolerance.Count(c => c == '`') == 2 &&
                   dipUnresolved.Count(c => c == '`') == 2,
                $"LateTelemetryInlineSummaries must have zero nested backticks and preserve unresolved CulturalProximity_Close. kinship='{dipKinship}', tol='{dipTolerance}', unres='{dipUnresolved}'.");
            if (hasLiveBundle)
            {
                Assert(dipKinship.Contains("CulturalProximity=`Kinship (0.85, CulturalProximity_Kinship)`", StringComparison.Ordinal) &&
                       dipTolerance.Contains("CulturalProximity=`Tolerance (0, CulturalProximity_Tolerance)`", StringComparison.Ordinal),
                    $"LateTelemetryInlineSummaries live CulturalProximity formatting mismatch: kinship='{dipKinship}', tol='{dipTolerance}'.");
            }

            // (d) CurrentRulesPanel.Sections (culture_religion)
            var rules = new MatchRulesSnapshotDto
            {
                GameId = view.Meta.GameId,
                CultureAndReligion = new CultureAndReligionRulesDto
                {
                    CulturalProximityBrackets = new List<CulturalProximityRuleDto>
                    {
                        new() { DefinitionName = "CulturalProximity_Kinship", RangeMin = 0.6f, RangeMax = 1f, RangeMinType = "Inclusive", RangeMaxType = "Inclusive" },
                        new() { DefinitionName = "CulturalProximity_Tolerance", RangeMin = 0.3f, RangeMax = 0.6f, RangeMinType = "Inclusive", RangeMaxType = "Exclusive" },
                        new() { DefinitionName = "Proximity_Close", RangeMin = 0.5f, RangeMax = 1f, RangeMinType = "Inclusive", RangeMaxType = "Inclusive" }
                    }
                }
            };
            string cr = CurrentRulesPanel.Format(view, rules, null, "culture_religion");
            Assert(cr.Contains("`Proximity_Close`", StringComparison.Ordinal) &&
                   cr.Contains("Proximity_Close", StringComparison.Ordinal),
                $"CurrentRulesPanel.Sections must keep unresolved Proximity_Close intact:\n{cr}");
            if (hasLiveBundle)
            {
                Assert(cr.Contains("Kinship (`CulturalProximity_Kinship`)", StringComparison.Ordinal) &&
                       cr.Contains("Tolerance (`CulturalProximity_Tolerance`)", StringComparison.Ordinal),
                    $"CurrentRulesPanel.Sections must localize CulturalProximity_Kinship/Tolerance:\n{cr}");
            }
        });

        runTest("DeepR18B-4: Biome_Temperate/Biome_Arctic2 render cleanly via FormatBiomeLabel & map_hex, and POI_NaturalModifier01..24 / Effect_NaturalModifier* resolve cleanly in breakdown & sim tags", () =>
        {
            var emptyEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var sampleEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["%Biome_TemperateTitle"] = "Temperate Woodland",
                ["%POI_NaturalModifier01Title"] = "Oasis",
                ["%POI_NaturalModifier08Title"] = "Coral Reef",
                ["%POI_NaturalModifier24Title"] = "Fog"
            };

            // (a) FormatBiomeLabel + breakdown + sim tag
            Assert(OfficialEnglishLocalization.FormatBiomeLabel("Biome_Temperate", emptyEn) == "Temperate (`Biome_Temperate`)" &&
                   OfficialEnglishLocalization.FormatBiomeLabel("Biome_Arctic2", emptyEn) == "Arctic 2 (`Biome_Arctic2`)" &&
                   OfficialEnglishLocalization.FormatBiomeLabel("Biome_Temperate", sampleEn) == "Temperate Woodland (`Biome_Temperate`)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Biome_Temperate", emptyEn) == "Temperate (Biome_Temperate)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Biome_Arctic2", emptyEn) == "Arctic 2 (Biome_Arctic2)" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Biome_Temperate", emptyEn) == "Temperate" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Biome_Arctic2", emptyEn) == "Arctic 2",
                "FormatBiomeLabel / Biome_* humanization mismatch.");

            // (b) map_hex emits Biome:Temperate (`Biome_Temperate`) and Biome:Arctic 2 (`Biome_Arctic2`)
            var view = BuildBaseView(seat: 0, turn: 320);
            int w = view.Meta.WorldWidth;
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 10 * w + 10,
                Column = 10,
                Row = 10,
                TerritoryIndex = 1,
                VisibilityState = "LiveVisible",
                Biome = "Biome_Temperate",
                TerrainType = "TerrainType_Grassland",
                NodeFlags = "Stoppable",
                BaseFims = new FimsDto { Food = 2 }
            });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 10 * w + 11,
                Column = 11,
                Row = 10,
                TerritoryIndex = 1,
                VisibilityState = "LiveVisible",
                Biome = "Biome_Arctic2",
                TerrainType = "TerrainType_Snow",
                NodeFlags = "Stoppable",
                BaseFims = new FimsDto { Industry = 1 }
            });
            string hexOut = LiveMapDatabase.ExecuteMapHex(view, 10, 10, null, null, radius: 1);
            Assert(hexOut.Contains("Biome:Temperate (`Biome_Temperate`)", StringComparison.Ordinal) &&
                   hexOut.Contains("Biome:Arctic 2 (`Biome_Arctic2`)", StringComparison.Ordinal),
                $"map_hex must render humanized Biome labels via FormatBiomeLabel:\n{hexOut}");

            // (c) POI_NaturalModifier* & Effect_NaturalModifier* in HumanizeBreakdownModifierLabel & HumanizeSimTag
            Assert(OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("POI_NaturalModifier01", sampleEn) == "Oasis (POI_NaturalModifier01)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("POI_NaturalModifier08", sampleEn) == "Coral Reef (POI_NaturalModifier08)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("POI_NaturalModifier24", sampleEn) == "Fog (POI_NaturalModifier24)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_NaturalModifier08", sampleEn) == "Coral Reef (Effect_NaturalModifier08)" &&
                   OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("POI_NaturalModifier08", emptyEn) == "Natural Modifier 08 (POI_NaturalModifier08)" &&
                   OfficialEnglishLocalization.HumanizeSimTag("POI_NaturalModifier01", sampleEn) == "Oasis" &&
                   OfficialEnglishLocalization.HumanizeSimTag("POI_NaturalModifier08", sampleEn) == "Coral Reef" &&
                   OfficialEnglishLocalization.HumanizeSimTag("POI_NaturalModifier24", sampleEn) == "Fog" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_NaturalModifier08", sampleEn) == "Coral Reef" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_NaturalModifier24", emptyEn) == "Natural Modifier 24",
                "POI_NaturalModifier* / Effect_NaturalModifier* injected/offline humanization mismatch.");

            // (d) Live AssetBundle sweep across POI_NaturalModifier01..24 when installed on host
            bool hasLiveBundle = !string.IsNullOrWhiteSpace(OfficialEnglishLocalization.TryResolveExactEnKey("%POI_NaturalModifier01Title"));
            if (hasLiveBundle)
            {
                for (int i = 1; i <= 24; i++)
                {
                    string key = $"POI_NaturalModifier{i:D2}";
                    string bd = OfficialEnglishLocalization.HumanizeBreakdownModifierLabel(key);
                    string tg = OfficialEnglishLocalization.HumanizeSimTag(key);
                    Assert(!bd.Equals(key, StringComparison.Ordinal) &&
                           !bd.StartsWith("Natural Modifier ", StringComparison.Ordinal) &&
                           bd.EndsWith($"({key})", StringComparison.Ordinal) &&
                           !string.IsNullOrWhiteSpace(tg) &&
                           !tg.StartsWith("POI_", StringComparison.Ordinal) &&
                           !tg.StartsWith("Natural Modifier ", StringComparison.Ordinal),
                        $"Live AssetBundle failed to resolve {key}: breakdown='{bd}', tag='{tg}'.");
                }
            }
        });

        runTest("DeepR18B-5: Strict line caps, zero LocalEmpire/EffectMapper, DeepR10B-6 zero forbidden quarter literals, and DeepR9C-1 parity", () =>
        {
            string root = FindRepoRoot();
            var owned = new (string RelPath, int MaxLines, bool CheckHygiene)[]
            {
                ("src/HumankindArena.CliHost/Localization/EffectHumanizer.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/LateSocietyEconomyPanels.cs", 600, true),
                ("src/HumankindArena.CliHost/Panels/LateTelemetryInlineSummaries.cs", 980, true),
                ("src/HumankindArena.CliHost/Map/MapHexAndPinsLens.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs", 890, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound18BEffectHumanizerAndLabelsTests.cs", 980, false)
            };

            foreach (var (relPath, maxLines, checkHygiene) in owned)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Missing Round 18B file: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"{relPath} has {lines.Length} lines (strict limit <= {maxLines}).");
                if (checkHygiene)
                {
                    string text = string.Join("\n", lines);
                    Assert(!text.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !text.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                        $"Production file {relPath} must contain zero LocalEmpire or EffectMapper references.");
                }
            }

            // DeepR10B-6 / DeepR14C / DeepR15D-5 guardrail: zero hardcoded Effect_Extension_Base_* quarter literals
            string humanizerSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Localization", "EffectHumanizer.cs"));
            Assert(!humanizerSrc.Contains("Effect_Extension_Base_CityCenter", StringComparison.Ordinal) &&
                   !humanizerSrc.Contains("Effect_Extension_Base_AdministrativeCenter", StringComparison.Ordinal) &&
                   !humanizerSrc.Contains("Effect_Extension_Base_Military", StringComparison.Ordinal),
                "EffectHumanizer.cs must uphold DeepR10B-6 with zero hardcoded Effect_Extension_Base_* quarter literals.");

            // DeepR9C-1 / DeepR15D-2 parity: keep InstantBattleWonMoralGain, NonFollowerCount, and Tag_MajorEmpire_Imperialist untouched
            var emptyEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Assert(OfficialEnglishLocalization.HumanizeSimProperty("InstantBattleWonMoralGain", emptyEn) == "InstantBattleWonMoralGain" &&
                   OfficialEnglishLocalization.HumanizeSimProperty("NonFollowerCount", emptyEn) == "NonFollowerCount" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Tag_MajorEmpire_Imperialist", emptyEn) == "Tag_MajorEmpire_Imperialist",
                "DeepR9C-1 / DeepR15D-2 parity regressed on InstantBattleWonMoralGain, NonFollowerCount, or Tag_MajorEmpire_Imperialist.");
        });
    }
}
