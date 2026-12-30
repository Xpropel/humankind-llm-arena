using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunCycle4CPanelsAndMarkupTests(Action<string, Action> Run)
    {
        Run("Cycle4C-1: CleanNativeMarkup strips Unity rich-text tags and HUMANKIND icon tokens while preserving %Key redaction and comparisons", () =>
        {
            Assert(LateTelemetryInlineSummaries.CleanNativeMarkup("<c=FFFFFF><b>+70</b></c>") == "+70",
                "Color and bold tags must be stripped cleanly.");
            Assert(LateTelemetryInlineSummaries.CleanNativeMarkup("[Bulletpoint] <c=FFFFFF><b>+70</b></c> [CombatStrength] from Anti-Air") == "+70 Combat Strength from Anti-Air",
                "Bulletpoint, rich-text tags, and CombatStrength token must be normalized cleanly.");

            string icons = LateTelemetryInlineSummaries.CleanNativeMarkup(
                "[FoodColored] Food, [IndustryColored], [MoneyColored], [ScienceColored], [InfluenceColored], [CultureColored], [FaithColored], [PublicOrderColored], [Morale], [PopulationColored]");
            Assert(icons == "Food, Industry, Money, Science, Influence, Influence, Faith, Stability, War Support, Population",
                $"Icon token mapping mismatch: `{icons}`");

            Assert(LateTelemetryInlineSummaries.CleanNativeMarkup("<size=110%>+20%[FoodColored]</size>") == "+20% Food",
                "Adjacent percent + icon token must insert clean separation space.");
            Assert(LateTelemetryInlineSummaries.CleanNativeMarkup("<i>Health < 50% and Power > 10</i>") == "Health < 50% and Power > 10",
                "Comparison operators '<' and '>' must never be stripped as HTML/Unity tags.");

            string withKey = LateTelemetryInlineSummaries.CleanNativeMarkup("[Bulletpoint] <c=FFFFFF><b>+10</b></c> %UnresolvedKey [FoodColored]");
            Assert(withKey == "+10 %UnresolvedKey Food",
                $"CleanNativeMarkup must preserve %Key for V065RenderFacts redaction. Got: `{withKey}`");
            string sanitized = EnginePanelInspector.SanitizePlayerText(withKey);
            Assert(!sanitized.Contains("%UnresolvedKey", StringComparison.Ordinal) &&
                   sanitized.Contains("+10 Unknown Food", StringComparison.Ordinal) &&
                   sanitized.Contains("Renderer fallback", StringComparison.Ordinal),
                $"SanitizePlayerText must redact preserved %Key with warning. Got: `{sanitized}`");

            Assert(LateTelemetryInlineSummaries.CleanNativeMarkup("[Bulletpoint]<b>  </b>") == string.Empty &&
                   LateTelemetryInlineSummaries.CleanNativeMarkup(null) == string.Empty,
                "Markup-only or null input must normalize to empty string.");
        });

        Run("Cycle4C-2: Native preview panels clean rich-text markup, compute Fortification PartsSum, add PropertyBreakdown aggregate note, and clarify UnitProperties units", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.SandboxFrame = 120;

            // 1. property_breakdown: markup cleaned + aggregate note + %Key redaction preserved
            string propText = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.PropertyBreakdownKind },
                SandboxFrame = 120, Succeeded = true, RequestStatus = "Completed",
                PropertyBreakdown = new PropertyBreakdownPreviewDto
                {
                    EntityGuid = 791UL, PropertyName = "FoodNet",
                    Lines = new List<NativeBreakdownLineDto>
                    {
                        new() { GainExact = 70m, BaseValue = "Fixed", Line = "<c=FFFFFF><b>+70</b></c> [FoodColored] City Base" },
                        new() { GainExact = 20m, BaseValue = "Modifier", Line = "[Bulletpoint] <c=FFFFFF><b>+20</b></c> %RawMissingFoodKey" }
                    }
                }
            });
            Assert(!propText.Contains("<c=", StringComparison.Ordinal) &&
                   !propText.Contains("<b>", StringComparison.Ordinal) &&
                   !propText.Contains("[Bulletpoint]", StringComparison.Ordinal) &&
                   !propText.Contains("[FoodColored]", StringComparison.Ordinal) &&
                   !propText.Contains("%RawMissingFoodKey", StringComparison.Ordinal) &&
                   propText.Contains("+70 Food City Base", StringComparison.Ordinal) &&
                   propText.Contains("+20 Unknown", StringComparison.Ordinal) &&
                   propText.Contains("aggregate/base group", StringComparison.Ordinal),
                $"property_breakdown formatting mismatch:\n{propText}");

            // 2. fortification_breakdown: PartsSum=115 + markup cleaned + partial/null/zero preservation
            string fortText = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.FortificationBreakdownKind },
                SandboxFrame = 120, Succeeded = true, RequestStatus = "Completed",
                FortificationBreakdown = new FortificationBreakdownPreviewDto
                {
                    SettlementGuid = 791UL, DistrictGuid = 201UL,
                    Parts = new List<FortificationBreakdownPartDto>
                    {
                        new() { GainExact = 95.0m, PropertyName = "Fortification", BaseValue = "Fixed", SourceCategory = "District", SourceType = "District", NumberOfSources = 1, LocalizedSourceName = "<c=FFFFFF><b>Walls</b></c>" },
                        new() { GainExact = 20.0m, PropertyName = "Fortification", BaseValue = "Modifier", SourceCategory = "Terrain", SourceType = "Terrain", NumberOfSources = 1, LocalizedSourceName = "[Bulletpoint] High Ground [CombatStrength]" }
                    }
                }
            });
            Assert(fortText.Contains("PartsTotal**: PartsSum=`115`", StringComparison.Ordinal) &&
                   fortText.Contains("Source=Walls", StringComparison.Ordinal) &&
                   fortText.Contains("Source=High Ground Combat Strength", StringComparison.Ordinal) &&
                   !fortText.Contains("<c=", StringComparison.Ordinal) &&
                   !fortText.Contains("[Bulletpoint]", StringComparison.Ordinal),
                $"fortification_breakdown formatting mismatch:\n{fortText}");

            string fortUnknown = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.FortificationBreakdownKind },
                SandboxFrame = 120, Succeeded = true, RequestStatus = "Completed",
                FortificationBreakdown = new FortificationBreakdownPreviewDto
                {
                    SettlementGuid = 791UL, DistrictGuid = 201UL,
                    Parts = new List<FortificationBreakdownPartDto> { new() { GainExact = null, SourceName = "Walls" } }
                }
            });
            Assert(fortUnknown.Contains("PartsSum=`unknown`", StringComparison.Ordinal),
                $"All-null fortification parts must report PartsSum=`unknown`, never 0:\n{fortUnknown}");

            // 3. unit_properties: HealthRegen ratio vs HP%/turn + EmbarkedNavalSpeed for land units + NavalSpeed for naval units
            string tankText = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.UnitPropertiesKind },
                SandboxFrame = 120, Succeeded = true, RequestStatus = "Completed",
                UnitProperties = new UnitPropertiesPreviewDto
                {
                    UnitGuid = 601UL, DefinitionName = "Unit_Era6_MainBattleTank",
                    IsAir = false, IsNaval = false, IsVehicle = true,
                    HealthRegenExact = 0.22m, LandSpeedExact = 6m, NavalSpeedExact = 8m,
                    HealthRegenBreakdown = new List<NativeBreakdownLineDto>
                    {
                        new() { GainExact = 2m, BaseValue = "Base", Line = "[Bulletpoint] <c=FFFFFF><b>+2</b></c> Base" },
                        new() { GainExact = 20m, BaseValue = "Modifier", Line = "[Bulletpoint] Friendly Territory" }
                    }
                }
            });
            Assert(tankText.Contains("Regen=`+0.22` (ratio; ×100 = HP%/turn)", StringComparison.Ordinal) &&
                   tankText.Contains("Health Regen Breakdown (2 lines; values in HP%/turn)", StringComparison.Ordinal) &&
                   tankText.Contains("EmbarkedNavalSpeed=`8`", StringComparison.Ordinal) &&
                   tankText.Contains("+2 Base", StringComparison.Ordinal) &&
                   !tankText.Contains("<c=", StringComparison.Ordinal) &&
                   !tankText.Contains("[Bulletpoint]", StringComparison.Ordinal),
                $"unit_properties land tank formatting mismatch:\n{tankText}");

            string shipText = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Selection = new NativeEmpireQueryRequest { Kind = EmpirePreviewChecks.UnitPropertiesKind },
                SandboxFrame = 120, Succeeded = true, RequestStatus = "Completed",
                UnitProperties = new UnitPropertiesPreviewDto
                {
                    DefinitionName = "NavalUnit_Era6_Battleship",
                    IsAir = false, IsNaval = true, IsVehicle = true, NavalSpeedExact = 6m
                }
            });
            Assert(shipText.Contains("NavalSpeed=`6`", StringComparison.Ordinal) &&
                   !shipText.Contains("EmbarkedNavalSpeed", StringComparison.Ordinal),
                $"Naval unit must keep NavalSpeed (not EmbarkedNavalSpeed):\n{shipText}");

            // 4. NativeCombatPreviewPanels: anti_air, territory_stealth_breakdown, manipulated_status markup stripping
            string aaText = NativeCombatPreviewPanels.Format(view, new NativeCombatQueryResponse
            {
                Selection = new NativeCombatQueryRequest { Kind = CombatPreviewChecks.AntiAirKind },
                SandboxFrame = 120, Succeeded = true, RequestStatus = "Completed",
                AntiAir = new AntiAirStrengthPreviewDto
                {
                    EmpireIndex = 0, TerritoryIndex = 3, TotalAntiAirStrengthExact = 70m,
                    Lines = new List<CombatBreakdownLineDto>
                    {
                        new() { GainExact = 70m, BaseValue = "None", Line = "[Bulletpoint] <c=FFFFFF><b>+70</b></c> [CombatStrength] AA Battery" }
                    }
                }
            });
            Assert(aaText.Contains("+70 Combat Strength AA Battery", StringComparison.Ordinal) &&
                   !aaText.Contains("<c=", StringComparison.Ordinal) && !aaText.Contains("[Bulletpoint]", StringComparison.Ordinal),
                $"anti_air markup cleanup mismatch:\n{aaText}");

            string stealthText = NativeCombatPreviewPanels.Format(view, new NativeCombatQueryResponse
            {
                Selection = new NativeCombatQueryRequest { Kind = CombatPreviewChecks.TerritoryStealthBreakdownKind },
                SandboxFrame = 120, Succeeded = true, RequestStatus = "Completed",
                TerritoryStealthBreakdown = new TerritoryStealthBreakdownPreviewDto
                {
                    TerritoryIndex = 3,
                    Lines = new List<CombatBreakdownLineDto>
                    {
                        new() { GainExact = -2m, BaseValue = "Standard", Line = "<c=FF0000><i>-2</i></c> [Bulletpoint] Radar Watch" }
                    }
                }
            });
            Assert(stealthText.Contains("-2 Radar Watch", StringComparison.Ordinal) &&
                   !stealthText.Contains("<c=", StringComparison.Ordinal) && !stealthText.Contains("<i>", StringComparison.Ordinal),
                $"territory_stealth_breakdown markup cleanup mismatch:\n{stealthText}");

            string manipText = NativeCombatPreviewPanels.Format(view, new NativeCombatQueryResponse
            {
                Selection = new NativeCombatQueryRequest { Kind = CombatPreviewChecks.ManipulatedStatusKind },
                SandboxFrame = 120, Succeeded = true, RequestStatus = "Completed",
                ManipulatedStatus = new ManipulatedStatusPreviewDto
                {
                    SettlementGuid = 791UL,
                    Categories = new List<ManipulatedStatusCategoryDto>
                    {
                        new()
                        {
                            Category = "StatusCategory_Negative",
                            EffectLines = new List<string> { "[Bulletpoint] <c=FFFFFF><b>-15%</b></c> [ScienceColored] %RawManipKey" },
                            CostModifierLines = new List<string> { "<c=FFFFFF><b>+25%</b></c> [IndustryColored] Cost" }
                        }
                    }
                }
            });
            Assert(manipText.Contains("-15% Science Unknown", StringComparison.Ordinal) &&
                   manipText.Contains("+25% Industry Cost", StringComparison.Ordinal) &&
                   !manipText.Contains("<c=", StringComparison.Ordinal) && !manipText.Contains("%RawManipKey", StringComparison.Ordinal),
                $"manipulated_status markup cleanup mismatch:\n{manipText}");
        });

        Run("Cycle4C-3: Standard panels render 1-line inline late-game summaries when populated, omit on narrow city slices (:infra/:queue/:units), and emit zero lines when null or wrong seat", () =>
        {
            var view = BuildBaseEra1View();
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1, OtherEmpireName = "Egyptians", OtherFactionName = "Civilization_Era1_Egypt",
                OtherEraIndex = 5, DiplomaticState = "War", IsAtWar = true
            });

            // Null baseline: zero late-game inline lines anywhere
            string milBase = EnginePanelInspector.InspectPanel(view, "military", null);
            string cityBase = EnginePanelInspector.InspectPanel(view, "cities", null);
            string infraBase = EnginePanelInspector.InspectPanel(view, "cities", "791:infra");
            string dipBase = EnginePanelInspector.InspectPanel(view, "diplomacy", null);
            string econBase = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(!milBase.Contains("Late-War Telemetry", StringComparison.Ordinal) &&
                   !cityBase.Contains("Late-Game City Alert", StringComparison.Ordinal) &&
                   !dipBase.Contains("Late-Game Diplomacy", StringComparison.Ordinal) &&
                   !econBase.Contains("Late-Game Society & Economy", StringComparison.Ordinal),
                "Offline/legacy views with null late-game telemetry must emit zero inline summary lines.");

            // Populate viewer-matched LateWarTelemetry & LateSocietyEconomy
            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 12, SandboxFrame = 120,
                OwnAirInfrastructure = new OwnAirInfrastructureDto { AirFieldsInProgressCount = 1 },
                TerritoryAirPatrols = new List<TerritoryAirPatrolDto>
                {
                    new() { TerritoryIndex = 3, PatrollingUnitCount = 2, OwnPatrollingUnitGuids = new List<ulong> { 901UL, 902UL } },
                    new() { TerritoryIndex = 7, PatrollingUnitCount = null, OwnPatrollingUnitGuids = new List<ulong> { 903UL } }
                },
                OwnAgentCap = new AgentCapSummaryDto { AgentCountingTowardHardCap = 2m, AgentHardCap = 4m },
                OwnStealthIntelSightings = new List<StealthIntelSightingDto> { new() { TileIndex = 410, Column = 10, Row = 5, EmpireIndex = 1 } },
                OwnArmyStatuses = new List<EntityActiveStatusesDto>
                {
                    new() { EntityGuid = 501UL, EntityKind = "Army", Statuses = new List<ActiveStatusDto> { new() { DefinitionName = "Status_Test" } } }
                },
                OwnSettlementSurveillance = new List<SettlementSurveillanceDto>
                {
                    new() { SettlementGuid = 791UL, IsManipulated = true, CrisisActive = true, CrisisTurnsBeforeNextMigration = 3, }
                },
                DiplomaticExhaustionAndLogs = new List<BilateralWarExhaustionDto>
                {
                    new()
                    {
                        OtherEmpireIndex = 1, NumberOfTurnsBeforeCanProposeAgain = 4,
                        AllOutWarTurnsAtZeroWarSupport = 2, AllOutWarWhitePeaceRefusedCount = 1,
                        AllOutWarSurrenderRefusedCount = 0, AllOutWarTurnsWithoutMoral = 0,
                        RecentLogEntries = new List<DiplomaticLogEntryDto> { new() { TurnNumber = 11, LogEntryType = "DiplomaticTransaction" } }
                    }
                }
            };
            view.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 12, SandboxFrame = 120,
                ClimateAndTimeline = new ClimateAndTimelineDto { GlobalEraIndex = 5, AtmospherePollutionLevel = 2 },
                CulturalProximity = new List<CulturalProximityDto> { new() { OtherEmpireIndex = 1, ProximityDefinitionName = "CulturalProximity_Close", ProximityValueExact = 0.75m } },
                OwnSettlementCultureAndTrade = new List<SettlementCultureTradeDto>
                {
                    new() { SettlementGuid = 791UL, CulturalOsmosisScoreExact = 12.5m, LandTradeRoadsCount = 3, NavalTradeRoadsCount = 1 }
                },
                ReligionBarriersAndTerritories = new ReligionBarriersAndTerritoriesDto { KnownBlockingEmpireIndices = new List<int> { 1 } },
                ExploredTransitLinks = new List<TransitLineDto> { new() { TransitKind = "Trainline", LeftTerritoryIndex = 3, RightTerritoryIndex = 4 } }
            };

            string milLive = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(milLive.Contains("Late-War Telemetry", StringComparison.Ordinal) &&
                   milLive.Contains("AirPatrols=`2`", StringComparison.Ordinal) &&
                   milLive.Contains("AirFieldsInProgress=`1`", StringComparison.Ordinal) &&
                   milLive.Contains("AgentCap=`2/4`", StringComparison.Ordinal) &&
                   milLive.Contains("StealthIntelSightings=`1`", StringComparison.Ordinal) &&
                   milLive.Contains("ActiveStatusEntities=`1`", StringComparison.Ordinal) &&
                   milLive.Contains("view_panel(tab=\"military\", targetId=\"late_war\" | \"patrols\" | \"stealth_intel\")", StringComparison.Ordinal),
                $"Military inline summary mismatch:\n{milLive}");

            string cityLive = EnginePanelInspector.InspectPanel(view, "cities", null);
            Assert(cityLive.Contains("Late-Game City Alert", StringComparison.Ordinal) &&
                   cityLive.Contains("Manipulated=`true`", StringComparison.Ordinal) &&
                   cityLive.Contains("CrisisActive=`true` (NextMigration=`3t`)", StringComparison.Ordinal) &&
                   !cityLive.Contains("WatchedBy=", StringComparison.Ordinal) &&
                   cityLive.Contains("CulturalOsmosisScore=`12.5`", StringComparison.Ordinal) &&
                   cityLive.Contains("TradeRoads(Land=`3`, Naval=`1`)", StringComparison.Ordinal),
                $"Full cities panel inline alert mismatch:\n{cityLive}");

            // Narrow city slices MUST NEVER emit late-game alert (protects FB#28(e) budget)
            string infraLive = EnginePanelInspector.InspectPanel(view, "cities", "791:infra");
            string queueLive = EnginePanelInspector.InspectPanel(view, "cities", "791:queue");
            string unitsLive = EnginePanelInspector.InspectPanel(view, "cities", "791:units");
            Assert(infraLive == infraBase &&
                   !infraLive.Contains("Late-Game City Alert", StringComparison.Ordinal) &&
                   !queueLive.Contains("Late-Game City Alert", StringComparison.Ordinal) &&
                   !unitsLive.Contains("Late-Game City Alert", StringComparison.Ordinal),
                "Narrow :infra/:queue/:units slices must never emit Late-Game City Alert.");

            string dipLive = EnginePanelInspector.InspectPanel(view, "diplomacy", null);
            Assert(dipLive.Contains("Late-Game Diplomacy", StringComparison.Ordinal) &&
                   dipLive.Contains("ProposeCooldown=`4t`", StringComparison.Ordinal) &&
                   dipLive.Contains("ZeroWSTurns=`2`", StringComparison.Ordinal) &&
                   dipLive.Contains("WhitePeaceRefused=`1`", StringComparison.Ordinal) &&
                   !dipLive.Contains("SurrenderRefused=", StringComparison.Ordinal) &&
                   dipLive.Contains("CulturalProximity=`CulturalProximity_Close (0.75)`", StringComparison.Ordinal) &&
                   dipLive.Contains("LogEntries=`1`", StringComparison.Ordinal) &&
                   dipLive.Contains("view_panel(tab=\"diplomacy\", targetId=\"1:exhaustion\")", StringComparison.Ordinal),
                $"Diplomacy inline summary mismatch:\n{dipLive}");

            string econLive = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econLive.Contains("Late-Game Society & Economy", StringComparison.Ordinal) &&
                   econLive.Contains("GlobalEra=`5`", StringComparison.Ordinal) &&
                   econLive.Contains("AtmospherePollutionLevel=`2`", StringComparison.Ordinal) &&
                   econLive.Contains("ExploredTransitLinks=`1`", StringComparison.Ordinal) &&
                   econLive.Contains("KnownBlockingReligions=`1`", StringComparison.Ordinal) &&
                   econLive.Contains("view_panel(tab=\"economy\", targetId=\"late_society\" | \"climate\" | \"transit\")", StringComparison.Ordinal),
                $"Economy inline summary mismatch:\n{econLive}");

            // AtmospherePollutionLevel=null must be omitted (not 0), while 0 must be rendered distinctly
            view.LateSocietyEconomy.ClimateAndTimeline.AtmospherePollutionLevel = null;
            string econNoAtm = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(!econNoAtm.Contains("AtmospherePollutionLevel=", StringComparison.Ordinal),
                "Null AtmospherePollutionLevel must be omitted, never fabricated as 0.");
            view.LateSocietyEconomy.ClimateAndTimeline.AtmospherePollutionLevel = 0;
            string econZeroAtm = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econZeroAtm.Contains("AtmospherePollutionLevel=`0`", StringComparison.Ordinal),
                "Native AtmospherePollutionLevel=0 must be preserved distinctly from null.");

            // Quiet city (all false / 0) must emit ZERO city alert
            view.LateWarTelemetry.OwnSettlementSurveillance[0] = new() { SettlementGuid = 791UL, IsManipulated = false, CrisisActive = false, };
            view.LateSocietyEconomy.OwnSettlementCultureAndTrade[0] = new() { SettlementGuid = 791UL, CulturalOsmosisScoreExact = 0m, LandTradeRoadsCount = 0, NavalTradeRoadsCount = 0 };
            Assert(!EnginePanelInspector.InspectPanel(view, "cities", null).Contains("Late-Game City Alert", StringComparison.Ordinal),
                "Quiet city with false/0 surveillance and culture/trade readings must emit zero Late-Game City Alert.");

            // Cross-seat mismatch must fail closed with zero inline lines even when alerts exist
            view.LateWarTelemetry.OwnSettlementSurveillance[0].IsManipulated = true;
            view.LateWarTelemetry.ViewerEmpireIndex = 3;
            view.LateSocietyEconomy.ViewerEmpireIndex = 3;
            Assert(!EnginePanelInspector.InspectPanel(view, "military", null).Contains("Late-War Telemetry", StringComparison.Ordinal) &&
                   !EnginePanelInspector.InspectPanel(view, "cities", null).Contains("Late-Game City Alert", StringComparison.Ordinal) &&
                   !EnginePanelInspector.InspectPanel(view, "diplomacy", null).Contains("Late-Game Diplomacy", StringComparison.Ordinal) &&
                   !EnginePanelInspector.InspectPanel(view, "economy", null).Contains("Late-Game Society & Economy", StringComparison.Ordinal),
                "Cross-seat ViewerEmpireIndex mismatch must fail closed with zero inline summary lines.");
        });
    }
}
