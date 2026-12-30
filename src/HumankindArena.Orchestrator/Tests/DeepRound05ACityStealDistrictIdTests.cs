using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    public static void RunDeepRound05ATests(Action<string, Action> run)
    {
        run("Round05A-1: Active Expansionist steal vs static TurnsToBeStolen false alarm (peacetime City=5/Camp=3 never emits BEING STOLEN; active steal renders remaining/total/territory/stealer)", () =>
        {
            // (a) Default DTO contract: unobserved active-steal readings stay null, never fabricated.
            var freshCity = new SettlementCompleteState();
            var freshSteal = new ActiveTerritoryStealDto();
            Assert(freshCity.IsActivelyBeingStolen == null &&
                   freshCity.ActiveStealRemainingTurns == null &&
                   freshCity.ActiveStealTotalTurns == null &&
                   freshCity.ActiveTerritorySteals.Count == 0 &&
                   freshSteal.TerritoryIndex == -1 &&
                   freshSteal.TileIndex == -1 &&
                   freshSteal.StealerEmpireIndex == null &&
                   freshSteal.TurnAtStart == null &&
                   freshSteal.TotalTurns == null &&
                   freshSteal.RemainingTurns == null,
                "Fresh steal DTOs must preserve null for unobserved readings.");

            // (b) Static peacetime City (TurnsToBeStolen=5) and Camp (TurnsToBeStolen=3) MUST NEVER emit BEING STOLEN.
            var v = BuildBaseEra1View();
            v.Meta.BridgeVersion = "0.6.17";
            v.Meta.EmpireIndex = 0;
            var city = v.Settlements[0];
            city.SettlementGuid = 818UL;
            city.Name = "Assur";
            city.Status = "City";
            city.TurnsToBeStolen = 5;
            city.IsActivelyBeingStolen = false;

            var camp = new SettlementCompleteState
            {
                SettlementGuid = 819UL,
                Name = "Edyno",
                Status = "Camp",
                MainTerritoryIndex = 14,
                TurnsToBeStolen = 3,
                IsActivelyBeingStolen = null
            };
            v.Settlements.Add(camp);

            string peacetimeFull = EnginePanelInspector.InspectPanel(v, "cities", "full");
            string peacetimeSummary = EnginePanelInspector.InspectPanel(v, "cities", "summary");
            Assert(!peacetimeFull.Contains("BEING STOLEN", StringComparison.Ordinal) &&
                   !peacetimeSummary.Contains("BEING STOLEN", StringComparison.Ordinal),
                $"Static peacetime TurnsToBeStolen (City=5, Camp=3) must NEVER trigger BEING STOLEN.\nFull:\n{peacetimeFull}\nSummary:\n{peacetimeSummary}");

            // (c) Active Expansionist annexation via ActiveTerritorySteals renders exact remaining/total/territory/stealer.
            city.IsActivelyBeingStolen = true;
            city.ActiveStealRemainingTurns = 2;
            city.ActiveStealTotalTurns = 5;
            city.ActiveTerritorySteals.Add(new ActiveTerritoryStealDto
            {
                TerritoryIndex = 12,
                TileIndex = 410,
                DistrictGuid = 5012UL,
                StealingArmyGuid = 77701UL,
                StealerEmpireIndex = 1,
                TurnAtStart = 144,
                TotalTurns = 5,
                RemainingTurns = 2
            });

            string activeCity = EnginePanelInspector.InspectPanel(v, "cities", "818");
            string activeSummary = EnginePanelInspector.InspectPanel(v, "cities", "summary");
            Assert(activeCity.Contains("**[BEING STOLEN by Expansionist: 2/5 turns left (Terr#12, by E1, armyId=77701)]**", StringComparison.Ordinal) &&
                   activeSummary.Contains("**[BEING STOLEN by Expansionist: 2/5 turns left (Terr#12, by E1, armyId=77701)]**", StringComparison.Ordinal),
                $"Active territory steal must render exact countdown, territory, stealer, and armyId.\nCity:\n{activeCity}\nSummary:\n{activeSummary}");

            // (d) CityFlags.DistrictCenterBeingStolen with unknown countdown must NOT fabricate remaining turns from static TurnsToBeStolen=5.
            camp.CityFlags = "DistrictCenterBeingStolen";
            string flagOnlyAlert = EnginePanelInspector.FormatBeingStolenAlert(camp);
            Assert(flagOnlyAlert.Contains("BEING STOLEN by Expansionist: active annexation (remaining turns unknown)", StringComparison.Ordinal) &&
                   !flagOnlyAlert.Contains("3 turns left", StringComparison.Ordinal),
                $"CityFlags.DistrictCenterBeingStolen without countdown must report unknown remaining turns, never static TurnsToBeStolen=3. Got: {flagOnlyAlert}");
        });

        run("Round05A-2: map_city Tier-2 exposes districtId=<guid> on built quarters and cities/<cityId>:built_districts (:district_ids) lists every built quarter with preview hints", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.BridgeVersion = "0.6.17";
            var city = v.Settlements[0];
            city.SettlementGuid = 13614UL;
            city.Name = "Sidon";
            city.Status = "City";
            city.MainTerritoryIndex = 7;
            city.AttachedTerritoryIndices = new List<int> { 7 };
            city.Districts = new List<DistrictCompleteState>
            {
                new()
                {
                    DistrictGuid = 40011UL,
                    DefinitionName = "Extension_Base_CityCenter",
                    LocalizedName = "Main Plaza",
                    DistrictType = "Extension",
                    Status = "Built",
                    Column = 10, Row = 5, TileIndex = 5 * v.Meta.WorldWidth + 10,
                    IsMainBorough = true, IsAdministrative = true, IsFortified = true, FortificationLevel = 25,
                    RansackHealthRatio = 1f,
                    Yields = new FimsDto { Food = 4, Industry = 4 }
                },
                new()
                {
                    DistrictGuid = 40012UL,
                    DefinitionName = "Extension_Base_Food",
                    LocalizedName = "Farmers Quarter",
                    DistrictType = "Extension",
                    Status = "Built",
                    Column = 11, Row = 5, TileIndex = 5 * v.Meta.WorldWidth + 11,
                    IsFortified = false, FortificationLevel = null,
                    RansackHealthRatio = 1f,
                    Yields = new FimsDto { Food = 8 }
                },
                new()
                {
                    DistrictGuid = 0UL,
                    DefinitionName = "Extension_Base_Industry",
                    LocalizedName = "Makers Quarter",
                    DistrictType = "Extension",
                    Status = "Built",
                    Column = 12, Row = 5, TileIndex = 5 * v.Meta.WorldWidth + 12,
                    IsFortified = false, FortificationLevel = 0,
                    Yields = new FimsDto { Industry = 6 }
                },
                new()
                {
                    DistrictGuid = 49999UL,
                    DefinitionName = "Exploitation_Tile",
                    DistrictType = "Exploitation",
                    Status = "Built",
                    Column = 13, Row = 5, TileIndex = 5 * v.Meta.WorldWidth + 13
                }
            };

            string mapCity = LiveMapDatabase.ExecuteMapCity(v, "13614", null);
            Assert(mapCity.Contains("(`districtId=40011`)", StringComparison.Ordinal) &&
                   mapCity.Contains("(`districtId=40012`)", StringComparison.Ordinal) &&
                   !mapCity.Contains("districtId=0", StringComparison.Ordinal),
                $"map_city Tier-2 must include districtId=<guid> on built quarters and never fabricate districtId=0.\nGot:\n{mapCity}");

            Assert(EnginePanelInspector.TryFormatBuiltDistrictsPanel(v, "13614:built_districts", out string builtPanel) &&
                   EnginePanelInspector.TryFormatBuiltDistrictsPanel(v, "13614:district_ids", out string aliasPanel) &&
                   builtPanel == aliasPanel,
                "Both :built_districts and :district_ids selectors must route identically.");

            Assert(builtPanel.Contains("`districtId=40011`", StringComparison.Ordinal) &&
                   builtPanel.Contains("`districtId=40012`", StringComparison.Ordinal) &&
                   builtPanel.Contains("`districtId=Unknown`", StringComparison.Ordinal) &&
                   builtPanel.Contains("`(10,5)`", StringComparison.Ordinal) &&
                   builtPanel.Contains("`(11,5)`", StringComparison.Ordinal) &&
                   builtPanel.Contains("FortLevel=`25 (Fortified)`", StringComparison.Ordinal) &&
                   builtPanel.Contains("FortLevel=`NotFortified`", StringComparison.Ordinal) &&
                   builtPanel.Contains("FortLevel=`0`", StringComparison.Ordinal) &&
                   !builtPanel.Contains("49999", StringComparison.Ordinal) &&
                   builtPanel.Contains("view_panel(tab=\"cities\", targetId=\"13614:district_props:<districtId>\")", StringComparison.Ordinal) &&
                   builtPanel.Contains("view_panel(tab=\"cities\", targetId=\"13614:fortification:<districtId>\")", StringComparison.Ordinal),
                $"FormatBuiltDistrictsPanel must enumerate built quarters with districtId, coords, Name, Status, Fort (distinguishing 0 vs null), and native preview hints.\nGot:\n{builtPanel}");

            Assert(!EnginePanelInspector.TryFormatBuiltDistrictsPanel(v, "13614:districts", out _) &&
                   !EnginePanelInspector.TryFormatBuiltDistrictsPanel(v, "13614:queue", out _) &&
                   EnginePanelInspector.TryFormatBuiltDistrictsPanel(v, "999999:built_districts", out string missing) &&
                   missing.StartsWith("ERROR:", StringComparison.Ordinal),
                "Unrelated city selectors must not match built_districts, and unknown/foreign cityId must fail closed.");
        });

        run("Round05A-3: map_city cleans already-extracted deposits (Already extracted status, zero 11-? placeholder spam) while preserving rich unextracted deposit quotes", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.BridgeVersion = "0.6.17";
            var city = v.Settlements[0];
            city.SettlementGuid = 13614UL;
            city.Name = "Cahokia";
            city.Status = "City";
            city.MainTerritoryIndex = 9;
            city.AttachedTerritoryIndices = new List<int> { 9 };
            int tileCopper = 4 * v.Meta.WorldWidth + 18;
            int tileHorses = 4 * v.Meta.WorldWidth + 19;
            city.Districts = new List<DistrictCompleteState>
            {
                new()
                {
                    DistrictGuid = 55001UL,
                    DefinitionName = "Extension_Base_Strategic01",
                    LocalizedName = "Horse Ranch",
                    DistrictType = "Extension",
                    Status = "Built",
                    Column = 19, Row = 4, TileIndex = tileHorses
                }
            };
            city.DepositDevelopmentOptions = new List<DepositDevelopmentOptionDto>
            {
                new()
                {
                    DepositIndex = 13, TileIndex = tileCopper, Column = 18, Row = 4, TerritoryIndex = 9,
                    ResourceName = "Resource02", NormalizedResourceId = "Strategic02", LocalizedResourceName = "Copper",
                    IsStrategic = true,
                    ExtractorDefinitionName = "Extension_Base_Strategic02", ExtractorLocalizedName = "Copper Mine",
                    AlreadyExtracted = true, ExtractionUnlocked = true, IsInSettlementCatalog = false
                },
                new()
                {
                    DepositIndex = 14, TileIndex = tileHorses, Column = 19, Row = 4, TerritoryIndex = 9,
                    ResourceName = "Resource01", NormalizedResourceId = "Strategic01", LocalizedResourceName = "Horses",
                    IsStrategic = true,
                    ExtractorDefinitionName = "Extension_Base_Strategic01", ExtractorLocalizedName = "Horse Ranch",
                    AlreadyExtracted = null, ExtractionUnlocked = true
                },
                new()
                {
                    DepositIndex = 15, TileIndex = 4 * v.Meta.WorldWidth + 20, Column = 20, Row = 4, TerritoryIndex = 9,
                    ResourceName = "Resource03", NormalizedResourceId = "Strategic03", LocalizedResourceName = "Iron",
                    IsStrategic = true,
                    ExtractorDefinitionName = "Extension_Base_Strategic03", ExtractorLocalizedName = "Iron Mine",
                    AlreadyExtracted = false, ExtractionUnlocked = true, IsInSettlementCatalog = true,
                    IsAvailable = true, IsPlacementValid = true, CanBuyWithMoney = true,
                    MoneyTotalCost = 180f, MoneyTotalExact = 180m, CanAffordMoney = true, CanDevelopNow = true
                }
            };

            string mapCity = LiveMapDatabase.ExecuteMapCity(v, "13614", null);
            Assert(mapCity.Contains("### Deposit Development", StringComparison.Ordinal) &&
                   mapCity.Contains("Copper [Strategic02, Resource02, Strategic]", StringComparison.Ordinal) &&
                   mapCity.Contains("Already extracted (depositId=13, cityId=13614)", StringComparison.Ordinal) &&
                   mapCity.Contains("Horses [Strategic01, Resource01, Strategic]", StringComparison.Ordinal) &&
                   mapCity.Contains("Already extracted (depositId=14, cityId=13614, districtId=55001)", StringComparison.Ordinal) &&
                   mapCity.Contains("Iron [Strategic03, Resource03, Strategic]", StringComparison.Ordinal) &&
                   mapCity.Contains("Money(allowed=yes, total=180, afford=yes)", StringComparison.Ordinal) &&
                   !mapCity.Contains("placement=?", StringComparison.Ordinal) &&
                   !mapCity.Contains("available=?", StringComparison.Ordinal) &&
                   !mapCity.Contains("instant Money=?", StringComparison.Ordinal) &&
                   !mapCity.Contains("buyout Money=?", StringComparison.Ordinal),
                $"map_city Deposit Development must emit concise 'Already extracted' without 11-? placeholder noise.\nGot:\n{mapCity}");
        });

        run("Round05A-4: cities/<cityId>:districts deduplicates 9x map_city boilerplate to ONCE at top and renders overbuild loss delta cleanly across :districts, compact catalog, map_city, and placement survey helper", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.BridgeVersion = "0.6.17";
            var city = v.Settlements[0];
            city.SettlementGuid = 818UL;
            city.Name = "Babylon";
            city.Status = "City";
            city.IsAbleToProduce = true;
            city.MainTerritoryIndex = 10;
            city.AttachedTerritoryIndices = new List<int> { 10 };

            int builtTileA = 6 * v.Meta.WorldWidth + 14;
            int builtTileB = 6 * v.Meta.WorldWidth + 15;
            int freeTile = 6 * v.Meta.WorldWidth + 16;

            city.Districts = new List<DistrictCompleteState>
            {
                new()
                {
                    DistrictGuid = 60001UL, DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter",
                    DistrictType = "Extension", Status = "Built", Column = 14, Row = 6, TileIndex = builtTileA,
                    Yields = new FimsDto { Food = 6, Stability = -10 }
                },
                new()
                {
                    DistrictGuid = 60002UL, DefinitionName = "Extension_Base_Military", LocalizedName = "Garrison",
                    DistrictType = "Extension", Status = "Built", Column = 15, Row = 6, TileIndex = builtTileB,
                    Yields = new FimsDto { Stability = 5 }
                }
            };

            var overbuildOptA = new DistrictPlacementOptionDto
            {
                TileIndex = builtTileA, Column = 14, Row = 6, TerritoryIndex = 10,
                HasExactEngineBreakdown = true,
                SettlementGain = new FimsDto { Food = -6, Industry = 12, Stability = -10 },
                OverallFims = new FimsDto { Food = -6, Industry = 12, Stability = -10 },
                OverbuiltDistrictDefinitionName = "Extension_Base_Food",
                OverbuiltDistrictLostFims = new FimsDto { Food = 6, Stability = -10, Pollution = 2 },
                OverbuiltDistrictLostPublicOrderNetExact = -10m,
                OverbuiltDistrictLostPollutionNetExact = 2m,
                OverbuiltDistrictLostFortificationBonusExact = 5m,
                BuildTime = 2
            };
            var overbuildOptB = new DistrictPlacementOptionDto
            {
                TileIndex = builtTileB, Column = 15, Row = 6, TerritoryIndex = 10,
                OverbuiltDistrictDefinitionName = "Extension_Base_Military",
                OverbuiltDistrictLostFims = new FimsDto { Stability = 5 },
                OverbuiltDistrictLostPublicOrderNetExact = 5m,
                OverbuiltDistrictLostFortificationBonusExact = 15m,
                BuildTime = 3
            };

            city.AvailableConstructions = new List<AvailableConstructionDto>
            {
                // 1 live overbuild-only district (free 0, ReplacesBuilt 2)
                new()
                {
                    DefinitionName = "Extension_Base_Industry", LocalizedName = "Makers Quarter", Category = "ExtensionDistrict",
                    IsAvailable = true, IsPositionable = true, AllowsBoroughExtension = true, ProductionCost = 200f,
                    ValidPlacementTileOrder = "EngineEvaluation", ValidPlacementTilesTotalCount = 2,
                    ValidPlacementTiles = new List<DistrictPlacementOptionDto> { overbuildOptA, overbuildOptB }
                },
                // 1 zero-snapshot district
                new()
                {
                    DefinitionName = "Extension_Base_PublicOrder", LocalizedName = "Commons Quarter", Category = "ExtensionDistrict",
                    IsAvailable = true, AllowsBoroughExtension = true, ProductionCost = 200f,
                    ValidPlacementTiles = new List<DistrictPlacementOptionDto>()
                }
            };
            // Plus 7 more snapshot-only overbuildable quarters (total = 9 districts!)
            string[] extraDefs =
            {
                "Extension_Base_Food", "Extension_Base_Money", "Extension_Base_Science",
                "Extension_Base_Military", "Extension_Base_VillageCenter",
                "Extension_Era1_QuarterA", "Extension_Era1_QuarterB"
            };
            foreach (string def in extraDefs)
            {
                city.AvailableConstructions.Add(new AvailableConstructionDto
                {
                    DefinitionName = def, LocalizedName = def, Category = "ExtensionDistrict",
                    IsAvailable = true, AllowsBoroughExtension = true, ProductionCost = 200f,
                    ValidPlacementTileOrder = "EngineTerritoryOrder", ValidPlacementTilesTotalCount = 1,
                    ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                    {
                        new() { TileIndex = freeTile, Column = 16, Row = 6, TerritoryIndex = 10 }
                    }
                });
            }

            static int CountOccurrences(string text, string needle)
            {
                int count = 0, pos = 0;
                while ((pos = text.IndexOf(needle, pos, StringComparison.Ordinal)) >= 0)
                {
                    count++;
                    pos += needle.Length;
                }
                return count;
            }

            string districtsPanel = EnginePanelInspector.InspectPanel(v, "cities", "818:districts");
            Assert(CountOccurrences(districtsPanel, "free snapshot hexes only, excludes `ReplacesBuilt` overbuilds") == 1 &&
                   CountOccurrences(districtsPanel, "snapshot can omit newly valid Free/`Ruin` hexes & `ReplacesBuilt` overbuilds") == 1 &&
                   !districtsPanel.Contains("call `map_city` for engine `ReplacesBuilt` overbuild candidates", StringComparison.Ordinal),
                $"cities/818:districts must emit snapshot/map_city legend ONCE at the top instead of repeating 9x.\nGot:\n{districtsPanel}");

            Assert(districtsPanel.Contains("free 0, ReplacesBuilt 2 (overbuild-only)", StringComparison.Ordinal) &&
                   districtsPanel.Contains("ReplacesBuilt:Farmers Quarter(Loses:F:+6, Stab:-10, Poll:+2, Fort:5)", StringComparison.Ordinal) &&
                   districtsPanel.Contains("ReplacesBuilt:Garrison(Loses:Stab:+5, Fort:15)", StringComparison.Ordinal),
                $"cities/818:districts must transparently explain free 0 overbuild-only counts and render OverbuiltDistrictLost* metrics.\nGot:\n{districtsPanel}");

            string compactDistricts = EnginePanelInspector.InspectPanel(v, "cities", "818:districts:compact");
            Assert(compactDistricts.Contains("free 0, ReplacesBuilt 2 (overbuild-only)", StringComparison.Ordinal) &&
                   compactDistricts.Contains("ReplacesBuilt:Farmers Quarter(Loses:F:+6, Stab:-10, Poll:+2, Fort:5)", StringComparison.Ordinal),
                $"Compact districts view must also surface overbuild-only status and lost yields.\nGot:\n{compactDistricts}");

            string compactMapCity = LiveMapDatabase.ExecuteMapCity(v, "818", "Extension_Base_Industry", compact: true);
            Assert(compactMapCity.Contains("OverbuildLoss:[F:+6, Stab:-10, Poll:+2, Fort:5]", StringComparison.Ordinal),
                $"map_city(compact=true) must surface OverbuildLoss when OverbuiltDistrictLost* is populated.\nGot:\n{compactMapCity}");

            string surveyTag = LiveMapDatabase.FormatOverbuildLossForPlacementSurvey(overbuildOptA, city.Districts[0]);
            Assert(surveyTag.Contains("ReplacesBuilt:Farmers Quarter(Loses:F:+6, Stab:-10, Poll:+2, Fort:5)", StringComparison.Ordinal) &&
                   surveyTag.Contains("NetDelta:[F:-6, I:+12, Stab:-10]", StringComparison.Ordinal),
                $"Placement survey helper must surface both lost yields and NetDelta. Got: {surveyTag}");
        });

        run("Round05A-5: Bridge steal extractor contracts (IL-verified allocator, zero LocalEmpire/EffectMapper) and <= 980 line cap on all Round 5A files", () =>
        {
            string stealSrc = StripCSharpComments(V065Code("src/HumankindLLMBridge/Extractors/SettlementStealFacts.cs"));
            string mapSrc = StripCSharpComments(V065Code("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs"));

            Assert(stealSrc.Contains("ArmyStealTerritoryActionAllocator", StringComparison.Ordinal) &&
                   stealSrc.Contains("ExpansionistStealTerritorySnapshot", StringComparison.Ordinal) &&
                   stealSrc.Contains("DistrictCenterBeingStolen", StringComparison.Ordinal) &&
                   stealSrc.Contains("ObservedTurn = currentTurn", StringComparison.Ordinal) &&
                   stealSrc.Contains("row.ObservedTurn=turn", StringComparison.Ordinal) &&
                   stealSrc.Contains("SameAnnexArmy", StringComparison.Ordinal) &&
                   !stealSrc.Contains("RemainingTurns =", StringComparison.Ordinal) &&
                   !stealSrc.Contains("turnAtStart.Value - currentTurn.Value", StringComparison.Ordinal) &&
                   StripCSharpComments(V065Code("src/HumankindArena.CliHost/Panels/ArmyActionTime.cs"))
                       .Contains("(long)start.Value-observed.Value+total.Value", StringComparison.Ordinal) &&
                   stealSrc.Contains("IsPositionVisibleFor", StringComparison.Ordinal) &&
                   stealSrc.Contains("IsArmyInvisibleToViewer", StringComparison.Ordinal) &&
                   stealSrc.Contains("KnownMajorOrUnknown", StringComparison.Ordinal),
                "SettlementStealFacts must bind L1 ArmyStealTerritoryActionAllocator + snapshot fallback with raw pin operands and seat/FoW gates. Only the client calculates the countdown.");

            Assert(mapSrc.Contains("PopulateActiveTerritoryStealFacts", StringComparison.Ordinal),
                "MapAndSettlementExtractor must invoke PopulateActiveTerritoryStealFacts.");

            foreach (var (name, code) in new[]
                     {
                         ("SettlementStealFacts.cs", stealSrc),
                         ("MapAndSettlementExtractor.cs", mapSrc)
                     })
            {
                Assert(!code.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                       !code.Contains("EffectMapper", StringComparison.Ordinal),
                    $"{name} must contain ZERO LocalEmpire or EffectMapper references.");
            }

            string[] round5AFiles =
            {
                "src/HumankindArena.Contracts/MapAndSettlementModels.cs",
                "src/HumankindArena.Contracts/SettlementStealAndDistrictModels.cs",
                "src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs",
                "src/HumankindLLMBridge/Extractors/SettlementStealFacts.cs",
                "src/HumankindArena.CliHost/Panels/SettlementDynamics.cs",
                "src/HumankindArena.CliHost/Panels/SettlementBuiltDistrictsPanel.cs",
                "src/HumankindArena.CliHost/Panels/SettlementPanels.cs",
                "src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.cs",
                "src/HumankindArena.CliHost/Map/MapCityLens.cs",
                "src/HumankindArena.CliHost/Map/MapCityLens.Yields.cs",
                "src/HumankindArena.CliHost/Map/MapCityLens.BuiltDistricts.cs",
                "src/HumankindArena.Orchestrator/Tests/DeepRound04BWondersCityDepositsTests.cs",
                "src/HumankindArena.Orchestrator/Tests/DeepRound05ACityStealDistrictIdTests.cs"
            };
            foreach (string rel in round5AFiles)
            {
                Assert(V065FileExists(rel), $"Missing Round 5A file: {rel}");
                int lines = V065LineCount(rel);
                Assert(lines > 0 && lines <= 980, $"{rel} has {lines} lines (cap 980).");
            }
        });
    }
}
