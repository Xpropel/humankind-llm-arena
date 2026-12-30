using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunCycle4BLiveTelemetryFixesTests(Action<string, Action> Run)
    {
        RunAntiAirPin52Tests(Run);
        RunStealthLayer52Tests(Run);
        Run("Audit18.18 A forged visible center must not reveal name, controller or position", () =>
        {
            var v=TacticalView(3);
            v.Meta.Turn=356;
            v.Meta.KnownFameStandings=[new(){EmpireIndex=0}];
            v.Economy.CityCounts=new(){ViewerEmpireIndex=3,Turn=356,SandboxFrame=v.Meta.SandboxFrame,
                ArmyCount=1,SettlementCount=0,CityCount=0,OccupiedCityCount=2,CapturedCityCount=0};
            v.Map.VisibleOccupiedCities=[new(){SettlementGuid=923,TerritoryIndex=6,CenterTileIndex=0,IsCaptured=true,
                OriginalEmpireIndex=3,ControllerEmpireIndex=0}];
            v.Map.ExploredHexTiles[0].TerritoryIndex=6;
            v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=6,SettlementGuid=923,SettlementCenterTileIndex=0,
                OwnerEmpireIndex=0,SettlementName="HiddenPlace",SettlementStatus="City",Claimed=true,IsOwnedByCity=true});
            string Read() { var b=new StringBuilder();OccupationReading.AppendPanel(b,v);return b.ToString(); }
            string fog=Read();
            Assert(!CityControlVisibility.Safe(v) && !fog.Contains("HiddenPlace") && !fog.Contains("occupied by E0") &&
                fog.Contains("VisibleOccupiedCenterTiles=unknown"),"Fogged center released.");
            v.Map.ExploredHexTiles[0].VisibilityState="LiveVisible";
            Assert(CityControlVisibility.Safe(v) && Read().Contains("HiddenPlace") && Read().Contains("occupied by E0"),
                "An actually visible home city was lost.");
            v.Meta.KnownFameStandings.Clear();
            Assert(!CityControlVisibility.Safe(v) && !Read().Contains("HiddenPlace"),"Hidden occupier leaked.");
        });

        Run("Cycle4B-2: LateWarTelemetryPanels formats permanent status sentinel as 'permanent', disambiguates DistrictAntiAir, and renders localized HealResourceAccess", () =>
        {
            var data = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 1,
                Turn = 356,
                SandboxFrame = 1200,
                OwnArmyStatuses = new List<EntityActiveStatusesDto>
                {
                    new()
                    {
                        EntityGuid = 5101UL,
                        EntityKind = "Unit",
                        Statuses = new List<ActiveStatusDto>
                        {
                            new()
                            {
                                DefinitionName = "Status_Unit_StartedAlliedTerritory",
                                LocalizedName = "Allied Territory Supply",
                                CategoryName = "Positive",
                                RemainingTurns = int.MaxValue,
                                InitialDuration = int.MaxValue,
                                TurnWhenApplied = 350,
                                State = "Active"
                            },
                            new()
                            {
                                DefinitionName = "Status_Unit_TimedBuff",
                                LocalizedName = "Field Rations",
                                CategoryName = "Positive",
                                RemainingTurns = 3,
                                InitialDuration = 5,
                                TurnWhenApplied = 354,
                                State = "Active"
                            }
                        }
                    }
                },
                OwnUnitAttritionDetails = new List<UnitAttritionDetailDto>
                {
                    new()
                    {
                        UnitGuid = 5101UL,
                        OwnerCollectionGuid = 5001UL,
                        HitpointsExact = 85m,
                        TrespassingDamageExact = 0m,
                        LostAtSeaDamageExact = 0m,
                        SpyHuntDamageExact = 0m,
                        MoneyOnDisbandExact = 120m,
                        IsStealthForBattle = false,
                        HealResourceAccess = new List<ResourceAccessDetailDto>
                        {
                            new()
                            {
                                Resource = "Coal (Resource03)",
                                ResourceDefinitionName = "Coal (Strategic03)",
                                MinimalLevelAccessExact = 1m,
                                OptimalLevelAccessExact = 2m
                            }
                        }
                    }
                },
                DistrictCombatDetails = new List<DistrictCombatDetailDto>
                {
                    new()
                    {
                        SettlementGuid = 949UL,
                        DistrictGuid = 9491UL,
                        TileIndex = 880,
                        FortificationHealthRatioExact = 1m,
                        FortificationBonusExact = 8m,
                        AntiAirCombatStrengthExact = 100m,
                        BombardmentDamageMultiplierExact = 0.75m,
                        HasTrainStation = true,
                        AllowsShipping = false,
                        IsHolySite = false,
                        IsOwnedByViewer = true
                    }
                }
            };

            var sbStatus = new StringBuilder();
            LateWarTelemetryPanels.AppendEntityStatuses(sbStatus, data, 5101UL);
            string statusText = sbStatus.ToString();
            Assert(statusText.Contains("Allied Territory Supply (permanent, Applied=T350", StringComparison.Ordinal) &&
                   statusText.Contains("Field Rations (3/5t, Applied=T354", StringComparison.Ordinal) &&
                   !statusText.Contains("2147483647", StringComparison.Ordinal),
                $"Permanent status sentinel (int.MaxValue) must render as 'permanent'. Got:\n{statusText}");

            var sbUnit = new StringBuilder();
            LateWarTelemetryPanels.AppendUnitAttritionAndArmyStealth(sbUnit, data, 5001UL);
            string unitText = sbUnit.ToString();
            Assert(unitText.Contains("HealResources=`Coal (Strategic03)(min=1, opt=2)`", StringComparison.Ordinal),
                $"Localized HealResourceAccess must render cleanly. Got:\n{unitText}");

            var sbDist = new StringBuilder();
            LateWarTelemetryPanels.AppendSettlementCrisisAndFortification(sbDist, data, 949UL);
            string distText = sbDist.ToString();
            Assert(distText.Contains("DistrictAntiAir", StringComparison.Ordinal) &&
                   distText.Contains("district-only; total territory AA incl. patrolling units via", StringComparison.Ordinal) &&
                   distText.Contains("view_panel(tab=\"military\", targetId=\"anti_air:<terrIdx>\")", StringComparison.Ordinal) &&
                   distText.Contains("AntiAir=`100`", StringComparison.Ordinal),
                $"District combat section must explicitly disambiguate DistrictAntiAir from total territory AA. Got:\n{distText}");
        });

        Run("Cycle4B-3: Bridge source contracts for native timeout, moral-only InfluenceType, resource/status localization, perf caches, DistrictCombatDetails relevance filter, and NationalProject DefinitionName", () =>
        {
            string mainWar = V065Code("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs");
            string dipWar = V065Code("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.Diplomacy.cs");
            string socExt = V065Code("src/HumankindLLMBridge/Extractors/LateSocietyEconomyExtractor.cs");
            string occExt = V065Code("src/HumankindLLMBridge/Extractors/OccupiedCityFacts.cs");

            Assert(dipWar.Contains("TimeoutEndTurn = ReadFieldExactInt(safeAmbassy, FiAmbassyTimeoutEndTurn)") &&
                !dipWar.Contains("MaxRecentDiplomaticLogEntries") && !dipWar.Contains("timeoutEndTurn - currentTurn"),
                "Forward the observed timeout and the full authorized history.");

            // 2. InfluenceType moral-only gating + resource localization
            Assert(dipWar.Contains("raw.LogEntryType == DiplomaticLogEntryType.InfluenceEvent", StringComparison.Ordinal) &&
                   dipWar.Contains("DiplomaticMoralInfluenceType.Count", StringComparison.Ordinal) &&
                   dipWar.Contains("ResolveResourceLocalizedTitle", StringComparison.Ordinal) &&
                   dipWar.Contains("ResourceAliases.LedgerName", StringComparison.Ordinal) &&
                   dipWar.Contains("LocalizationResolver.Localize(", StringComparison.Ordinal),
                "LateWarTelemetryExtractor.Diplomacy.cs must gate InfluenceType to InfluenceEvent != Count and localize resources via LocalizationResolver.");

            // 3. Entity map pre-build, StatusCollectionIndex < 0 short-circuit, status normalization, DistrictCombatDetails relevance filter
            Assert(mainWar.Contains("BuildLiveEntityMaps()", StringComparison.Ordinal) &&
                   mainWar.Contains("simulationEntitiesByGuid", StringComparison.Ordinal) &&
                   mainWar.Contains("StatusCollectionIndex", StringComparison.Ordinal) &&
                   mainWar.Contains("statusColIdx.HasValue && statusColIdx.Value < 0", StringComparison.Ordinal) &&
                   mainWar.Contains("NormalizeActiveStatusNames", StringComparison.Ordinal) &&
                   mainWar.Contains("fortBonusExact.Value > 0m", StringComparison.Ordinal) &&
                   mainWar.Contains("fortHealthExact.Value < 1m", StringComparison.Ordinal) &&
                   mainWar.Contains("antiAirExact.Value > 0m", StringComparison.Ordinal) &&
                   mainWar.Contains("di.TrainStation", StringComparison.Ordinal) &&
                   mainWar.Contains("di.AllowShipping", StringComparison.Ordinal) &&
                   mainWar.Contains("isHolySite == true", StringComparison.Ordinal),
                "LateWarTelemetryExtractor.cs must pre-build live entity maps, short-circuit StatusCollectionIndex < 0, normalize status titles, and filter inert districts.");

            // 4. NationalProject direct definition-name resolution + perf optimization in LateSocietyEconomyExtractor.cs
            Assert(socExt.Contains("NationalProjectInConstruction", StringComparison.Ordinal) &&
                   socExt.Contains("ResolveNationalProjectDefinitionName", StringComparison.Ordinal) &&
                   socExt.Contains("ProjectViewerRules.ObservedStage", StringComparison.Ordinal) &&
                   socExt.Contains("LastCompletionTileIndex", StringComparison.Ordinal) &&
                   !socExt.Contains("Math.Floor(completedCount", StringComparison.Ordinal) &&
                   socExt.Contains("BuildOwnSettlementMap", StringComparison.Ordinal) &&
                   socExt.Contains("CompileTransitRowReader", StringComparison.Ordinal) &&
                   !socExt.Contains("ComputeTerritoryExploredPercentage", StringComparison.Ordinal),
                "LateSocietyEconomyExtractor.cs must resolve completed NationalProject DefinitionName and use optimized territory/settlement/transit loops.");

            Assert(!occExt.Contains("OccupyingEmpireName") && !occExt.Contains("ResolveKnownOccupierName") &&
                occExt.Contains("DiplomaticViewerRules.KnowsMajor(v.Meta,holder)") &&
                occExt.Contains("!game.IsPositionVisibleFor(tile,viewer)") &&
                occExt.Contains("if (!CityControlVisibility.Safe(v))v.Map.VisibleOccupiedCities=null"),
                "Occupation details require a visible, validated center and known controller.");

            // 6. Strict file line ceilings
            (string Path, int Cap)[] caps =
            {
                ("src/HumankindArena.Contracts/EmpireCompleteHumanView.cs", 900),
                ("src/HumankindLLMBridge/Extractors/OccupiedCityFacts.cs", 900),
                ("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.cs", 800),
                ("src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.Diplomacy.cs", 800),
                ("src/HumankindLLMBridge/Extractors/LateSocietyEconomyExtractor.cs", 800),
                ("src/HumankindArena.CliHost/Panels/OccupationReading.cs", 900),
                ("src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.cs", 650),
                ("src/HumankindArena.CliHost/Panels/LateSocietyEconomyPanels.cs", 600),
                ("src/HumankindArena.Orchestrator/Tests/Cycle4BLiveTelemetryFixesTests.cs", 350)
            };
            foreach (var (rel, cap) in caps)
            {
                int lines = V065LineCount(rel);
                Assert(lines > 0 && lines <= cap, $"{rel} has {lines} lines (cap {cap}).");
            }
        });
    }
}
