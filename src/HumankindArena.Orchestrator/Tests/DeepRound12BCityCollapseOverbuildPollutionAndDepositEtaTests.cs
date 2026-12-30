using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class DeepRound12BCityCollapseOverbuildPollutionAndDepositEtaTests
{
    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR12B-1: FormatCompactCityBreakdown collapses >=3 identical non-zero & zero rows in Stability (60x -7, 35x 0) and Industry (38x +6) with exact sums, wire-order invariance, and <3 verbatim", () =>
        {
            var view = BuildBaseView();
            var city = view.Settlements[0];
            city.StabilityCurrent = 100f;
            city.StabilityTarget = 100f;
            city.LiveMeasures = new SettlementLiveMeasuresDto { PublicOrderMaximum = 100f };

            // 60x District: -7 (= -420), 35x District: 0, Settlement +40, Luxury +520, ClampMax -40 => Uncapped = 140%, +40% buffer
            var stabRows = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Settlement", Operation = "Add", Gain = 40f, GainExact = 40m },
                new() { Label = "Effect_Luxury_Test", Operation = "Add", Gain = 520f, GainExact = 520m },
                new() { Label = "ClampMax", Operation = "Min", Gain = -40f, GainExact = -40m }
            };
            for (int i = 0; i < 60; i++)
                stabRows.Add(new PropertyBreakdownLineDto { Label = "District", Operation = "Add", Gain = -7f, GainExact = -7m });
            for (int i = 0; i < 35; i++)
                stabRows.Add(new PropertyBreakdownLineDto { Label = "District", Operation = "Add", Gain = 0f, GainExact = 0m });
            city.StabilityBreakdown = stabRows;

            var firstAnchor = city.StabilityBreakdown[0];
            var (hdrA, linesA) = EnginePanelInspector.FormatStabilityBreakdownWithUncapped(city);
            Assert(ReferenceEquals(city.StabilityBreakdown[0], firstAnchor),
                "FormatStabilityBreakdownWithUncapped must never mutate raw StabilityBreakdown order.");

            city.StabilityBreakdown.Reverse();
            var (hdrB, linesB) = EnginePanelInspector.FormatStabilityBreakdownWithUncapped(city);
            Assert(hdrA == hdrB && linesA == linesB,
                $"Stability collapse must be deterministic regardless of wire order.\nA: {hdrA} | {linesA}\nB: {hdrB} | {linesB}");
            Assert(hdrA.Contains("Uncapped=`140%` -> Clamped=`100%` (**`+40%` buffer above 100% cap**)", StringComparison.Ordinal) &&
                   linesA.Contains("District (x60 @ -7 = -420)", StringComparison.Ordinal) &&
                   linesA.Contains("Zero-value modifiers (35): District (x35)", StringComparison.Ordinal) &&
                   linesA.Contains("SettlementBase: `+40`", StringComparison.Ordinal) &&
                   linesA.Contains("CapClamp_100%: `-40`", StringComparison.Ordinal) &&
                   !linesA.Contains("District: `-7`", StringComparison.Ordinal) &&
                   linesA.Length < 300,
                $"Stability collapse mismatch (len={linesA.Length}).\nHdr: {hdrA}\nLines: {linesA}");

            // Industry breakdown: 38x District [Add] +6 (= +228), 2x District [Add] +12 (<3 verbatim),
            // 4x Terr#7 District [Add] +6 (distinct location), 3x District [Percent] +0.05 (distinct op),
            // 4x District [Add] 0, 1x Unobserved null
            var indRows = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "District", Operation = "Add", Gain = 12f, GainExact = 12m },
                new() { Label = "District", Operation = "Add", Gain = 12f, GainExact = 12m },
                new() { Label = "Unobserved", Operation = "Add", Gain = null, GainExact = null }
            };
            for (int i = 0; i < 38; i++)
                indRows.Add(new PropertyBreakdownLineDto { Label = "District", Operation = "Add", Gain = 6f, GainExact = 6m });
            for (int i = 0; i < 4; i++)
                indRows.Add(new PropertyBreakdownLineDto { Label = "District", Operation = "Add", TerritoryIndex = 7, Gain = 6f, GainExact = 6m });
            for (int i = 0; i < 3; i++)
                indRows.Add(new PropertyBreakdownLineDto { Label = "District", Operation = "Percent", Gain = 0.05f, GainExact = 0.05m });
            for (int i = 0; i < 4; i++)
                indRows.Add(new PropertyBreakdownLineDto { Label = "District", Operation = "Add", Gain = 0f, GainExact = 0m });
            city.IndustryBreakdown = indRows;

            string indFormatted = EnginePanelInspector.FormatCompactCityBreakdown(indRows);
            Assert(indFormatted.Contains("District [Add] (x38 @ +6 = +228)", StringComparison.Ordinal) &&
                   indFormatted.Contains("Terr#7 District [Add] (x4 @ +6 = +24)", StringComparison.Ordinal) &&
                   indFormatted.Contains("District [Percent] (x3 @ +0.05 = +0.15)", StringComparison.Ordinal) &&
                   indFormatted.Contains("Unobserved [Add]: `unknown`", StringComparison.Ordinal) &&
                   indFormatted.Contains("Zero-value modifiers (4): District [Add] (x4)", StringComparison.Ordinal) &&
                   CountOccurrences(indFormatted, "District [Add]: `+12`") == 2,
                $"Industry breakdown collapse mismatch:\n{indFormatted}");

            string fullCityPanel = EnginePanelInspector.InspectPanel(view, "cities", "818");
            Assert(fullCityPanel.Contains("District (x60 @ -7 = -420)", StringComparison.Ordinal) &&
                   fullCityPanel.Contains("Zero-value modifiers (35): District (x35)", StringComparison.Ordinal) &&
                   fullCityPanel.Contains("- **Industry Breakdown (Engine Native Modifiers)**:", StringComparison.Ordinal) &&
                   fullCityPanel.Contains("District [Add] (x38 @ +6 = +228)", StringComparison.Ordinal),
                $"cities/818 full panel must wire collapsed Stability & Industry breakdowns:\n{fullCityPanel}");

            // Small city (<3 identical rows) stays 100% verbatim
            var smallCity = new SettlementCompleteState
            {
                SettlementGuid = 819UL, Name = "Small", Status = "City", StabilityTarget = 86f,
                LiveMeasures = new SettlementLiveMeasuresDto { PublicOrderMaximum = 100f },
                StabilityBreakdown = new List<PropertyBreakdownLineDto>
                {
                    new() { Label = "Settlement", GainExact = 100m },
                    new() { Label = "District", GainExact = -7m },
                    new() { Label = "District", GainExact = -7m },
                    new() { Label = "District", GainExact = 0m },
                    new() { Label = "District", GainExact = 0m }
                }
            };
            var (_, smallStab) = EnginePanelInspector.FormatStabilityBreakdownWithUncapped(smallCity);
            Assert(CountOccurrences(smallStab, "District: `-7`") == 2 &&
                   CountOccurrences(smallStab, "District: `0`") == 2 &&
                   !smallStab.Contains("(x2", StringComparison.Ordinal) &&
                   !smallStab.Contains("Zero-value modifiers", StringComparison.Ordinal),
                $"Small cities (<3 identical rows) must stay 100% verbatim. Got: {smallStab}");
        });

        runTest("DeepR12B-2: pollutionDisabled=true suppresses Poll:/LostPollution/Pollution/t/pollution= across all 6 sites while pollutionDisabled=false preserves Patrol #85 & DeepRound05A verbatim", () =>
        {
            var view = BuildOverbuildAndCatalogView();
            var city = view.Settlements[0];
            var overbuildOpt = city.AvailableConstructions[0].ValidPlacementTiles[0];

            // Site 1: MapCityLens.Yields.cs
            string lostEnabled = LiveMapDatabase.FormatOverbuildLossMetrics(overbuildOpt);
            string lostDisabled = LiveMapDatabase.FormatOverbuildLossMetrics(overbuildOpt, pollutionDisabled: true);
            string tagEnabled = LiveMapDatabase.FormatOverbuildLossTag(overbuildOpt, city.Districts[0]);
            string tagDisabled = LiveMapDatabase.FormatOverbuildLossTag(overbuildOpt, city.Districts[0], pollutionDisabled: true);
            string surveyEnabled = LiveMapDatabase.FormatOverbuildLossForPlacementSurvey(overbuildOpt, city.Districts[0]);
            string surveyDisabled = LiveMapDatabase.FormatOverbuildLossForPlacementSurvey(overbuildOpt, city.Districts[0], pollutionDisabled: true);
            Assert(lostEnabled == "F:+6, Stab:-10, Poll:+2, Fort:5" &&
                   lostDisabled == "F:+6, Stab:-10, Fort:5" &&
                   tagEnabled == "ReplacesBuilt:Farmers Quarter(Loses:F:+6, Stab:-10, Poll:+2, Fort:5)" &&
                   tagDisabled == "ReplacesBuilt:Farmers Quarter(Loses:F:+6, Stab:-10, Fort:5)" &&
                   surveyEnabled.Contains("Poll:+2", StringComparison.Ordinal) &&
                   !surveyDisabled.Contains("Poll:", StringComparison.Ordinal),
                $"Site 1 (MapCityLens.Yields) mismatch.\nEnabled: {tagEnabled}\nDisabled: {tagDisabled}");

            var pollOnlyOpt = new DistrictPlacementOptionDto { OverbuiltDistrictLostPollutionNetExact = 4m };
            Assert(LiveMapDatabase.HasOverbuildLossData(pollOnlyOpt, pollutionDisabled: false) &&
                   !LiveMapDatabase.HasOverbuildLossData(pollOnlyOpt, pollutionDisabled: true) &&
                   LiveMapDatabase.FormatOverbuildLossMetrics(pollOnlyOpt, pollutionDisabled: true) == string.Empty,
                "Pollution-only overbuild loss must suppress completely when pollutionDisabled=true.");

            // Site 2: MapDynamicInputs.cs
            string compEnabled = LiveMapDatabase.PlacementComponents(overbuildOpt);
            string compDisabled = LiveMapDatabase.PlacementComponents(overbuildOpt, pollutionDisabled: true);
            Assert(compEnabled.Contains("LostPollution=+2", StringComparison.Ordinal) &&
                   !compDisabled.Contains("LostPollution", StringComparison.Ordinal) &&
                   compDisabled.Contains("LostStability=-10", StringComparison.Ordinal),
                $"Site 2 (MapDynamicInputs.PlacementComponents) mismatch.\nEnabled: {compEnabled}\nDisabled: {compDisabled}");

            var brkOpt = new DistrictPlacementOptionDto
            {
                TileIndex = overbuildOpt.TileIndex, Column = overbuildOpt.Column, Row = overbuildOpt.Row, TerritoryIndex = 3,
                BreakdownRequestStatus = "Completed",
                BreakdownDistrictGain = new FimsDto { Industry = 5, Stability = -10 },
                OverbuiltDistrictDefinitionName = "Extension_Base_Food",
                OverbuiltDistrictLostFims = new FimsDto { Food = 6, Stability = -10, Pollution = 2 },
                OverbuiltDistrictLostPublicOrderNetExact = -10m,
                OverbuiltDistrictLostPollutionNetExact = 2m
            };
            Assert(LiveMapDatabase.FormatPlacementBreakdown(brkOpt, brkOpt.Column, brkOpt.Row).Contains("LostPollution=+2", StringComparison.Ordinal) &&
                   !LiveMapDatabase.FormatPlacementBreakdown(brkOpt, brkOpt.Column, brkOpt.Row, pollutionDisabled: true).Contains("LostPollution", StringComparison.Ordinal),
                "Site 2 (MapDynamicInputs.FormatPlacementBreakdown) must gate LostPollution on pollutionDisabled.");

            // Site 5 helpers directly: FormatCompactImmediateGains & FormatCatalogItemDescription
            var mixedGains = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "GrowthNet", Gain = 22f },
                new() { Label = "PollutionNet", Gain = 8f },
                new() { Label = "PollutionHealingNet", Gain = -3f }
            };
            Assert(EnginePanelInspector.FormatCompactImmediateGains(mixedGains) == "+22 Food, +8 Pollution/t, -3 Pollution Healing/t" &&
                   EnginePanelInspector.FormatCompactImmediateGains(mixedGains, pollutionDisabled: true) == "+22 Food",
                "Site 5 FormatCompactImmediateGains must skip PollutionNet/PollutionHealingNet only when pollutionDisabled=true.");

            var nativeGains = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "<c=44AAFF>+164 [ScienceColored]</c>", BaseValueCode = 0, GainExact = 163.824m, Gain = 163.824f },
                new() { Label = "+82 [Pollution]", BaseValueCode = 0, GainExact = 82m, Gain = 82f },
                new() { Label = "+5 [PublicOrderColored]", BaseValueCode = 0, GainExact = 5m, Gain = 5f }
            };
            Assert(EnginePanelInspector.FormatCompactImmediateGains(nativeGains).Contains("+82 Pollution (+82)", StringComparison.Ordinal) &&
                   EnginePanelInspector.FormatCompactImmediateGains(nativeGains, pollutionDisabled: true) == "+164 Science (+163.824), +5 Stability (+5)",
                "Site 5 FormatCompactImmediateGains must filter BaseValueCode native Pollution rows only when pollutionDisabled=true.");

            var effectLines = new List<string>
            {
                "+2 Science per Researcher (Science Specialist); +2 Pollution/t on each matching District (Food)",
                "+5 Industry, -5 Pollution/t per Forest",
                "+10 Pollution/t on City"
            };
            string? descEnabled = EnginePanelInspector.FormatCatalogItemDescription("Infrastructure_Test", 300, effectLines);
            string? descDisabled = EnginePanelInspector.FormatCatalogItemDescription("Infrastructure_Test", 300, effectLines, pollutionDisabled: true);
            Assert(descEnabled != null && descEnabled.Contains("Pollution/t", StringComparison.Ordinal) &&
                   descDisabled == "+2 Science per Researcher (Science Specialist); +5 Industry" &&
                   !descDisabled.Contains("Pollution", StringComparison.OrdinalIgnoreCase),
                $"Site 5 FormatCatalogItemDescription pollution clause stripping mismatch.\nEnabled: {descEnabled}\nDisabled: {descDisabled}");

            // Now run live panels/tools under BOTH pollutionDisabled=true AND pollutionDisabled=false!
            view.Economy.PollutionEnabled = false;
            string mapCompactOff = LiveMapDatabase.ExecuteMapCity(view, "818", "Extension_Base_Industry", compact: true);
            string mapFullOff = LiveMapDatabase.ExecuteMapCity(view, "818", "Extension_Base_Industry", compact: false);
            string districtsOff = EnginePanelInspector.InspectPanel(view, "cities", "818:districts");
            string districtsCompactOff = EnginePanelInspector.InspectPanel(view, "cities", "818:districts:compact");
            string infraOff = EnginePanelInspector.InspectPanel(view, "cities", "818:infra");
            string infraCompactOff = EnginePanelInspector.InspectPanel(view, "cities", "818:infra:compact");
            string compactSummaryOff = EnginePanelInspector.FormatCityCompactBuildSummary(city, view);
            string sitesOff = EnginePanelInspector.InspectPanel(view, "cities", "818:sites");
            var placementsOff = InspectionAndMetaToolHandler.ReadPlacementPage(
                view, 0, view.Meta.Turn, "818:placements", "1", BuildMockPlacementResponder(overbuildOpt), CancellationToken.None)
                .GetAwaiter().GetResult();

            Assert(placementsOff.Succeeded &&
                   !mapCompactOff.Contains("Poll:", StringComparison.Ordinal) &&
                   mapCompactOff.Contains("OverbuildLoss:[F:+6, Stab:-10, Fort:5]", StringComparison.Ordinal) &&
                   !mapFullOff.Contains("LostPollution", StringComparison.Ordinal) &&
                   !placementsOff.Feedback.Contains("Poll:", StringComparison.Ordinal) &&
                   placementsOff.Feedback.Contains("ReplacesBuilt:Farmers Quarter(Loses:F:+6, Stab:-10, Fort:5)", StringComparison.Ordinal) &&
                   !districtsOff.Contains("Poll:", StringComparison.Ordinal) &&
                   !districtsCompactOff.Contains("Poll:", StringComparison.Ordinal) &&
                   !infraOff.Contains("Pollution", StringComparison.OrdinalIgnoreCase) &&
                   !infraCompactOff.Contains("Pollution", StringComparison.OrdinalIgnoreCase) &&
                   !compactSummaryOff.Contains("Pollution", StringComparison.OrdinalIgnoreCase) &&
                   !sitesOff.Contains("pollution=", StringComparison.Ordinal) &&
                   !sitesOff.Contains("healing=", StringComparison.Ordinal),
                $"pollutionDisabled=true leaked dead pollution tokens across one of the 6 audited sites.\n" +
                $"mapCompact:\n{mapCompactOff}\nplacements:\n{placementsOff.Feedback}\ninfra:\n{infraOff}\nsites:\n{sitesOff}");

            // Pollution enabled: Patrol #85 & DeepRound05A remain 100% intact
            view.Economy.PollutionEnabled = true;
            string mapCompactOn = LiveMapDatabase.ExecuteMapCity(view, "818", "Extension_Base_Industry", compact: true);
            string districtsOn = EnginePanelInspector.InspectPanel(view, "cities", "818:districts");
            string infraOn = EnginePanelInspector.InspectPanel(view, "cities", "818:infra");
            string compactSummaryOn = EnginePanelInspector.FormatCityCompactBuildSummary(city, view);
            string sitesOn = EnginePanelInspector.InspectPanel(view, "cities", "818:sites");
            var placementsOn = InspectionAndMetaToolHandler.ReadPlacementPage(
                view, 0, view.Meta.Turn, "818:placements", "1", BuildMockPlacementResponder(overbuildOpt), CancellationToken.None)
                .GetAwaiter().GetResult();

            Assert(placementsOn.Succeeded &&
                   mapCompactOn.Contains("OverbuildLoss:[F:+6, Stab:-10, Poll:+2, Fort:5]", StringComparison.Ordinal) &&
                   districtsOn.Contains("ReplacesBuilt:Farmers Quarter(Loses:F:+6, Stab:-10, Poll:+2, Fort:5)", StringComparison.Ordinal) &&
                   placementsOn.Feedback.Contains("ReplacesBuilt:Farmers Quarter(Loses:F:+6, Stab:-10, Poll:+2, Fort:5)", StringComparison.Ordinal) &&
                   infraOn.Contains("+8 Pollution/t", StringComparison.Ordinal) &&
                   compactSummaryOn.Contains("+8 Pollution/t", StringComparison.Ordinal) &&
                   sitesOn.Contains("pollution=4 | healing=-1", StringComparison.Ordinal),
                $"pollutionDisabled=false must preserve Poll:+2, +8 Pollution/t, and site pollution= verbatim.\n" +
                $"mapCompact:\n{mapCompactOn}\nplacements:\n{placementsOn.Feedback}\ninfra:\n{infraOn}\nsites:\n{sitesOn}");
        });

        runTest("DeepR12B-3: Overbuild Loses: sign clarity note appears on :placements and MapCityLens when overbuild rows are shown and is omitted on free-only views", () =>
        {
            const string expectedNote =
                "*Overbuild note*: `Loses:` shows the replaced district's current signed yields (replacing a negative `Stab:-X` district removes that penalty, gaining `+X` Stability).";

            var view = BuildOverbuildAndCatalogView();
            var overbuildOpt = view.Settlements[0].AvailableConstructions[0].ValidPlacementTiles[0];

            string mapCompact = LiveMapDatabase.ExecuteMapCity(view, "818", "Extension_Base_Industry", compact: true);
            string mapFull = LiveMapDatabase.ExecuteMapCity(view, "818", "Extension_Base_Industry", compact: false);
            var placements = InspectionAndMetaToolHandler.ReadPlacementPage(
                view, 0, view.Meta.Turn, "818:placements", "1", BuildMockPlacementResponder(overbuildOpt), CancellationToken.None)
                .GetAwaiter().GetResult();

            Assert(placements.Succeeded &&
                   placements.Feedback.Contains(expectedNote, StringComparison.Ordinal) &&
                   placements.Feedback.Contains("ReplacesBuilt:Farmers Quarter(Loses:F:+6, Stab:-10, Poll:+2, Fort:5)", StringComparison.Ordinal) &&
                   mapCompact.Contains(expectedNote, StringComparison.Ordinal) &&
                   mapFull.Contains(expectedNote, StringComparison.Ordinal),
                $"Overbuild sign clarity note missing on :placements or MapCityLens.\nPlacements:\n{placements.Feedback}\nMapCompact:\n{mapCompact}");

            // When freeOnly=true hides all overbuild rows, note must NOT appear
            string mapFreeOnly = LiveMapDatabase.ExecuteMapCity(view, "818", "Extension_Base_Industry", compact: true, freeOnly: true);
            Assert(!mapFreeOnly.Contains("*Overbuild note*:", StringComparison.Ordinal),
                $"Overbuild note must not appear when no overbuild row is shown (freeOnly=true).\nGot:\n{mapFreeOnly}");
        });

        runTest("DeepR12B-4: SettlementIndex and SettlementPanels (summary & full queue) resolve localized labels for Infrastructure_Money_Family05_01 & Repeatable_PublicOrder via AvailableConstructions fallback", () =>
        {
            var view = BuildBaseView();
            view.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 818UL, Name = "Aššur", Status = "City", IsCapital = true, IsAbleToProduce = true,
                    Column = 10, Row = 10, MainTerritoryIndex = 3, AttachedTerritoryIndices = new List<int> { 3 },
                    Population = 20f, PopulationLimit = 24f, StabilityCurrent = 90f, StabilityTarget = 95f,
                    CurrentPublicOrderState = "Jubilation", TargetPublicOrderState = "Jubilation",
                    Yields = new FimsDto { Food = 100f, Industry = 150f, Money = 120f, Science = 110f, Faith = 10f },
                    ConstructionQueue = new List<QueuedConstructionDto>
                    {
                        new() { QueueIndex = 0, DefinitionName = "Infrastructure_Money_Family05_01", LocalizedName = "", ProductionCost = 900f, InvestedProduction = 300f, TargetTileIndex = -1 }
                    },
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new() { DefinitionName = "Infrastructure_Money_Family05_01", LocalizedName = "Stock Exchange", Category = "Infrastructure", IsAvailable = true, ProductionCost = 900f }
                    }
                },
                new()
                {
                    SettlementGuid = 819UL, Name = "Nineveh", Status = "City", IsAbleToProduce = true,
                    Column = 14, Row = 10, MainTerritoryIndex = 4, AttachedTerritoryIndices = new List<int> { 4 },
                    Population = 18f, PopulationLimit = 22f, StabilityCurrent = 85f, StabilityTarget = 90f,
                    CurrentPublicOrderState = "Contentment", TargetPublicOrderState = "Jubilation",
                    Yields = new FimsDto { Food = 90f, Industry = 120f, Money = 80f, Science = 95f, Faith = 8f },
                    ConstructionQueue = new List<QueuedConstructionDto>
                    {
                        new() { QueueIndex = 0, DefinitionName = "Repeatable_PublicOrder", LocalizedName = "Repeatable_PublicOrder", ProductionCost = 400f, InvestedProduction = 100f, TargetTileIndex = -1 }
                    },
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new() { DefinitionName = "Repeatable_PublicOrder", LocalizedName = "Public Ceremonies", Category = "Project", IsAvailable = true, ProductionCost = 400f }
                    }
                },
                new()
                {
                    SettlementGuid = 820UL, Name = "Babylon", Status = "City", IsAbleToProduce = true,
                    Column = 18, Row = 10, MainTerritoryIndex = 5, AttachedTerritoryIndices = new List<int> { 5 },
                    Population = 15f, PopulationLimit = 20f, StabilityCurrent = 80f, StabilityTarget = 85f,
                    CurrentPublicOrderState = "Contentment", TargetPublicOrderState = "Contentment",
                    Yields = new FimsDto { Food = 80f, Industry = 100f, Money = 70f, Science = 85f, Faith = 5f },
                    ConstructionQueue = new List<QueuedConstructionDto>
                    {
                        new() { QueueIndex = 0, DefinitionName = "Infrastructure_Custom_Mod01", LocalizedName = "%ConstructibleCustomTitle", ProductionCost = 500f, InvestedProduction = 50f, TargetTileIndex = -1 }
                    },
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new() { DefinitionName = "Infrastructure_Custom_Mod01", LocalizedName = "Custom Foundry", Category = "Infrastructure", IsAvailable = true, ProductionCost = 500f }
                    }
                }
            };

            string expectedStock = OfficialEnglishLocalization.FormatDefinitionLabel("Stock Exchange", "Infrastructure_Money_Family05_01");
            string expectedCeremony = OfficialEnglishLocalization.FormatDefinitionLabel("Public Ceremonies", "Repeatable_PublicOrder");
            string expectedMod = "Custom Foundry (`Infrastructure_Custom_Mod01`)";
            Assert(!expectedStock.StartsWith("`", StringComparison.Ordinal) &&
                   !expectedCeremony.StartsWith("`", StringComparison.Ordinal),
                $"Expected human titles before definition IDs, got stock='{expectedStock}', ceremony='{expectedCeremony}'.");

            string indexPanel = EnginePanelInspector.SettlementIndex(view);
            string summaryPanel = EnginePanelInspector.InspectPanel(view, "cities", "summary");
            string fullBabylon = EnginePanelInspector.InspectPanel(view, "cities", "820");

            Assert(indexPanel.Contains($"[0] {expectedStock}", StringComparison.Ordinal) &&
                   indexPanel.Contains($"[0] {expectedCeremony}", StringComparison.Ordinal) &&
                   indexPanel.Contains($"[0] {expectedMod}", StringComparison.Ordinal) &&
                   !indexPanel.Contains("[0] Infrastructure_Money_Family05_01 ", StringComparison.Ordinal) &&
                   !indexPanel.Contains("[0] Repeatable_PublicOrder ", StringComparison.Ordinal) &&
                   !indexPanel.Contains("%ConstructibleCustomTitle", StringComparison.Ordinal),
                $"SettlementIndex must render localized labels instead of raw internal IDs.\nIndex:\n{indexPanel}");

            Assert(summaryPanel.Contains($"`[0]` {expectedStock}", StringComparison.Ordinal) &&
                   summaryPanel.Contains($"`[0]` {expectedCeremony}", StringComparison.Ordinal) &&
                   summaryPanel.Contains($"`[0]` {expectedMod}", StringComparison.Ordinal) &&
                   fullBabylon.Contains($"`[0]` {expectedMod}", StringComparison.Ordinal),
                $"SettlementPanels summary & full queue must fall back to AvailableConstructions.LocalizedName.\nSummary:\n{summaryPanel}\nFull:\n{fullBabylon}");
        });

        runTest("DeepR12B-5: ExtractionLocked deposit resolves live unlocking tech title + queued ETA vs not-queued/unobserved across cities panel & map_city with zero hardcoded tech IDs", () =>
        {
            var view = BuildBaseView();
            view.Economy.ResearchNet = 250f;
            view.Economy.ResearchNetExact = 250m;
            view.Economy.Resources = new List<EmpireResourceStateDto>
            {
                new()
                {
                    Name = "Resource08", LocalizedName = "Uranium", IsStrategic = true, IsExtractionUnlocked = false,
                    UnlockInfo = "TechnologyDefinition|Technology_Custom_NuclearFission|Era6"
                },
                new()
                {
                    Name = "Resource07", LocalizedName = "Aluminium", IsStrategic = true, IsExtractionUnlocked = false
                }
            };
            view.Technology = new TechnologyCompleteState
            {
                QueueObserved = true,
                ResearchNetExact = 250m,
                Queue = new List<QueuedTechnologyDto>
                {
                    new() { QueueIndex = 0, DefinitionName = "Technology_Custom_Prereq", LocalizedName = "Prereq Tech", CostExact = 750m, InvestedScienceExact = 0m },
                    new() { QueueIndex = 1, DefinitionName = "Technology_Custom_NuclearFission", LocalizedName = "Nuclear Fission", CostExact = 1000m, InvestedScienceExact = 0m }
                },
                AllTechnologies = new List<TechnologyNodeDto>
                {
                    new() { DefinitionName = "Technology_Custom_Prereq", LocalizedName = "Prereq Tech", EraIndex = 6, State = "Available" },
                    new()
                    {
                        DefinitionName = "Technology_Custom_NuclearFission", LocalizedName = "Nuclear Fission", EraIndex = 6, State = "Available",
                        UnlockedConstructibles = new List<string> { "Extension_Base_Strategic08" }
                    },
                    new()
                    {
                        DefinitionName = "Technology_Custom_BauxiteRefining", LocalizedName = "Bauxite Refining", EraIndex = 6, State = "Available",
                        NativeUnlocks = new List<TechnologyUnlockDto>(),
                        UnlockedConstructibles = new List<string> { "Extension_Base_Strategic07" }
                    }
                }
            };

            var city = view.Settlements[0];
            city.DepositDevelopmentOptions = new List<DepositDevelopmentOptionDto>
            {
                new()
                {
                    DepositIndex = 21, TileIndex = 301, Column = 11, Row = 10, TerritoryIndex = 3,
                    ResourceName = "Resource08", NormalizedResourceId = "Strategic08", LocalizedResourceName = "Uranium",
                    IsStrategic = true, ExtractorDefinitionName = "Extension_Base_Strategic08", ExtractorLocalizedName = "Uranium Mine",
                    AlreadyExtracted = false, ExtractionUnlocked = false, CanDevelopNow = false, BlockReason = "ExtractionLocked"
                },
                new()
                {
                    DepositIndex = 22, TileIndex = 302, Column = 12, Row = 10, TerritoryIndex = 3,
                    ResourceName = "Resource07", NormalizedResourceId = "Strategic07", LocalizedResourceName = "Aluminium",
                    IsStrategic = true, ExtractorDefinitionName = "Extension_Base_Strategic07", ExtractorLocalizedName = "Aluminium Mine",
                    AlreadyExtracted = false, ExtractionUnlocked = false, CanDevelopNow = false, BlockReason = "ExtractionLocked"
                }
            };

            string cityPanel = EnginePanelInspector.InspectPanel(view, "cities", "818");
            string mapCityPanel = LiveMapDatabase.ExecuteMapCity(view, "818", null);

            foreach (string rendered in new[] { cityPanel, mapCityPanel })
            {
                Assert(rendered.Contains("BlockReason=`ExtractionLocked` (needs Nuclear Fission [Technology_Custom_NuclearFission], queued ETA ~7t)", StringComparison.Ordinal) &&
                       rendered.Contains("BlockReason=`ExtractionLocked` (needs Bauxite Refining [Technology_Custom_BauxiteRefining], not queued)", StringComparison.Ordinal),
                    $"ExtractionLocked must show live unlocking tech title + queued cumulative ETA vs not queued.\nRendered:\n{rendered}");
            }

            // Department queue head with ExactTurnsRemaining = 2
            view.Technology.QueueSource = ResearchVisibility.Department;
            view.Technology.Queue = new List<QueuedTechnologyDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Technology_Custom_NuclearFission", LocalizedName = "Nuclear Fission", ExactTurnsRemaining = 2 }
            };
            string deptSection = EnginePanelInspector.FormatSettlementDepositOptionsSection(city, view);
            Assert(deptSection.Contains("BlockReason=`ExtractionLocked` (needs Nuclear Fission [Technology_Custom_NuclearFission], queued ETA ~2t)", StringComparison.Ordinal),
                $"Department-queue ExactTurnsRemaining must render queued ETA ~2t.\nGot:\n{deptSection}");

            // Current department clocks use the same research stock for each
            // technology, so a deposit cannot sum them into an unlock estimate.
            view.Meta.BridgeVersion=ArenaRelease.Current;
            view.Technology.QueueObserved=true;
            view.Technology.QueueViewerEmpireIndex=view.Meta.EmpireIndex;
            view.Technology.Queue[0].QueueIndex=1;
            view.Technology.Queue.Insert(0,new(){QueueIndex=0,DefinitionName="Earlier",ExactTurnsRemaining=4});
            var target=view.Technology.AllTechnologies.Single(n=>n.DefinitionName=="Technology_Custom_NuclearFission");
            target.IsInQueue=true;target.ExactTurnsRemaining=2;
            string Reading()=>EnginePanelInspector.FormatSettlementDepositOptionsSection(city,view);
            Assert(Reading().Contains("queued, Game ETA 2t for this item") && !Reading().Contains("~6t"),
                "Two item timers turned into a synthetic cumulative completion time.");
            target.ExactTurnsRemaining=view.Technology.Queue[1].ExactTurnsRemaining=null;
            Assert(Reading().Contains("queued, ETA unavailable"),"A missing duration was divided out of stock/rate.");
            view.Meta.BridgeVersion="0.6.17";

            // Unobserved queue must report queue unobserved instead of falsely claiming not queued
            view.Technology.QueueObserved = false;
            view.Technology.Queue.Clear();
            string unobsSection = EnginePanelInspector.FormatSettlementDepositOptionsSection(city, view);
            Assert(unobsSection.Contains("BlockReason=`ExtractionLocked` (needs Bauxite Refining [Technology_Custom_BauxiteRefining], queue unobserved)", StringComparison.Ordinal),
                $"QueueObserved=false must report queue unobserved (never not queued).\nGot:\n{unobsSection}");
        });

        runTest("DeepR12B-6: Source hygiene (zero hardcoded tech IDs in deposit unlock hint) and strict Round 12B file line caps", () =>
        {
            string root = FindRepoRoot();
            string dynamicsSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "SettlementDynamics.cs"));
            Assert(dynamicsSrc.Contains("PlayerUnlockFacts.Extractor", StringComparison.Ordinal) &&
                   dynamicsSrc.Contains("ResearchQueueTiming.Turns", StringComparison.Ordinal) &&
                   !dynamicsSrc.Contains("Technology_Era", StringComparison.Ordinal),
                "SettlementDynamics.cs must resolve deposit unlock tech purely via PlayerUnlockFacts/ResearchQueueTiming with zero hardcoded Technology_Era* IDs.");

            foreach (var (relPath, cap) in new[]
                     {
                         ("src/HumankindArena.CliHost/Panels/PanelInspectorCore.cs", 980),
                         ("src/HumankindArena.CliHost/Panels/SettlementPanels.cs", 970),
                         ("src/HumankindArena.CliHost/Panels/SettlementIndex.cs", 200),
                         ("src/HumankindArena.CliHost/Panels/SettlementDynamics.cs", 980),
                         ("src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.cs", 975),
                         ("src/HumankindArena.CliHost/Panels/SettlementOperations.cs", 980),
                         ("src/HumankindArena.CliHost/Map/MapCityLens.Yields.cs", 980),
                         ("src/HumankindArena.CliHost/Map/MapCityLens.cs", 970),
                         ("src/HumankindArena.CliHost/Map/MapCityLens.BuiltDistricts.cs", 980),
                         ("src/HumankindArena.CliHost/Map/MapDynamicInputs.cs", 980),
                         ("src/HumankindArena.Orchestrator/Tools/LiveCityCatalog.cs", 980),
                         ("src/HumankindArena.Orchestrator/Tests/DeepRound12BCityCollapseOverbuildPollutionAndDepositEtaTests.cs", 980)
                     })
            {
                string fullPath = Path.Combine(root, relPath);
                Assert(File.Exists(fullPath), $"Missing Round 12B file: {relPath}");
                int lines = File.ReadAllLines(fullPath).Length;
                Assert(lines > 0 && lines <= cap, $"{relPath} exceeded strict line cap {cap} ({lines} lines).");
            }
        });
    }

    private static EmpireCompleteHumanView BuildBaseView()
    {
        const int w = 80;
        int centerTile = 10 * w + 10;
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r12b",
                LoadId = "load-r12b",
                SandboxFrame = 3560,
                Turn = 356,
                WorldWidth = w,
                WorldHeight = 50,
                NumberOfMajorEmpires = 4,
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
                CityCountingTowardCap = 2,
                MoneyStock = 12000f,
                InfluenceStock = 5000f,
                PublicOrderCrisisThreshold = 30f,
                PublicOrderEcstaticThreshold = 90f
            },
            Map = new()
            {
                HexTilesIncluded = true,
                ExploredTerritories = new List<TerritoryCompleteState>
                {
                    new() { TerritoryIndex = 3, Name = "Assyria", OwnerEmpireIndex = 0, SettlementGuid = 818UL, SettlementStatus = "City" }
                },
                ExploredHexTiles = new List<HexTileCompleteState>
                {
                    new() { TileIndex = centerTile, Column = 10, Row = 10, TerritoryIndex = 3, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Grassland" }
                }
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
                    Column = 10,
                    Row = 10,
                    MainTerritoryIndex = 3,
                    AttachedTerritoryIndices = new List<int> { 3 },
                    Population = 30f,
                    PopulationLimit = 32f,
                    StabilityCurrent = 95f,
                    StabilityTarget = 100f,
                    CurrentPublicOrderState = "Jubilation",
                    TargetPublicOrderState = "Jubilation",
                    Fortification = 50f,
                    Yields = new FimsDto { Food = 400f, Industry = 420f, Money = 310f, Science = 290f, Faith = 25f, Influence = 40f }
                }
            }
        };
    }

    private static EmpireCompleteHumanView BuildOverbuildAndCatalogView()
    {
        var view = BuildBaseView();
        int w = view.Meta.WorldWidth;
        int overbuildTile = 10 * w + 11;
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = overbuildTile, Column = 11, Row = 10, TerritoryIndex = 3,
            VisibilityState = "LiveVisible", TerrainType = "TerrainType_Grassland",
            DistrictName = "Extension_Base_Food", BaseFims = new FimsDto { Food = 2 }
        });

        var city = view.Settlements[0];
        city.Districts = new List<DistrictCompleteState>
        {
            new()
            {
                DistrictGuid = 5001UL, TileIndex = overbuildTile, Column = 11, Row = 10,
                DistrictType = "Extension", DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter",
                Status = "Built", HealthRatio = 1f, RansackHealthRatio = 1f,
                PublicOrderNet = -10f, PollutionNet = 4f, PollutionHealingNet = -1f,
                Yields = new FimsDto { Food = 6f, Industry = 0f, Money = 0f, Science = 0f, Influence = 0f, Faith = 0f }
            }
        };

        var overbuildOpt = new DistrictPlacementOptionDto
        {
            TileIndex = overbuildTile, Column = 11, Row = 10, TerritoryIndex = 3,
            RawTileFims = new FimsDto { Food = 2f },
            OverbuiltDistrictDefinitionName = "Extension_Base_Food",
            OverbuiltDistrictLostFims = new FimsDto { Food = 6f, Stability = -10f, Pollution = 2f },
            OverbuiltDistrictLostPublicOrderNetExact = -10m,
            OverbuiltDistrictLostPollutionNetExact = 2m,
            OverbuiltDistrictLostFortificationBonusExact = 5m
        };

        city.AvailableConstructions = new List<AvailableConstructionDto>
        {
            new()
            {
                DefinitionName = "Extension_Base_Industry",
                LocalizedName = "Makers Quarter",
                Category = "ExtensionDistrict",
                IsAvailable = true,
                IsPositionable = true,
                AllowsBoroughExtension = true,
                ProductionCost = 400f,
                ValidPlacementTileOrder = "EngineEvaluation",
                ValidPlacementTilesTotalCount = 1,
                ValidPlacementTiles = new List<DistrictPlacementOptionDto> { overbuildOpt }
            },
            new()
            {
                DefinitionName = "Infrastructure_Food_Family03_03",
                LocalizedName = "Industrial Silos",
                Category = "SettlementImprovement",
                IsAvailable = true,
                IsPositionable = false,
                ProductionCost = 800f,
                ImmediateCityGainsAvailable = true,
                ImmediateCityGainLines = new List<PropertyBreakdownLineDto>
                {
                    new() { Label = "GrowthNet", Gain = 22f },
                    new() { Label = "PollutionNet", Gain = 8f }
                },
                EffectLines = new List<string>
                {
                    "+2 Food on each matching District (Farmers Quarter); +2 Pollution/t on each matching District (Farmers Quarter)"
                }
            }
        };
        return view;
    }

    private static Func<int, DistrictPlacementPreviewRequestDto, CancellationToken, Task<DistrictPlacementPreviewResponseDto?>> BuildMockPlacementResponder(
        DistrictPlacementOptionDto overbuildOpt) =>
        (seat, req, _) => Task.FromResult<DistrictPlacementPreviewResponseDto?>(new DistrictPlacementPreviewResponseDto
        {
            ViewerEmpireIndex = seat,
            SettlementGuid = req.SettlementGuid,
            DistrictDefinitionName = req.DistrictDefinitionName,
            BreakdownColumn = req.BreakdownColumn,
            BreakdownRow = req.BreakdownRow,
            Succeeded = true,
            RequestStatus = "Completed",
            Scope = req.Scope,
            ResultFrame = req.Scope?.Frame ?? 0,
            ValidTiles = new List<DistrictPlacementOptionDto> { overbuildOpt }
        });

    private static int CountOccurrences(string text, string needle)
    {
        int count = 0, pos = 0;
        while ((pos = text.IndexOf(needle, pos, StringComparison.Ordinal)) >= 0)
        {
            count++;
            pos += needle.Length;
        }
        return count;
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
