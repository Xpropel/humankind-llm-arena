using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-01 city/economy/map HighCapacity display-limit scaling and hygiene suite:
/// - SR01-CE-1: CityBuildMenuFormatters catalog pagination, district coords, and compact summary scale under HighCapacity while preserving default pins.
/// - SR01-CE-2: TreasuryReading.FormatTopMilitaryUpkeepRollup scales beyond 6 under HighCapacity/explicit limit with strict seat isolation.
/// - SR01-CE-3: LiveMapDatabase.ExecuteMapCity placement pagination scales beyond 24 under HighCapacity/explicit pageSize.
/// - SR01-CE-4: BoroughImpact.Describe sole-neighbor warning scales beyond 6 under HighCapacity/explicit maxAffectedSites.
/// - SR01-CE-5: LiveMapDatabase.FormatRoutePreview and FormatGoToDeepWaterHazardBanner scale DeepWater coord samples beyond 8/5 under HighCapacity.
/// - SR01-CE-6: Line caps, consistent EOL, zero UTF-8 BOM, balanced braces, strict-gate purity, and zero .Take(N) truncation in SettlementExpansion/DistrictPlacementDetails.
/// </summary>
public static class SR01CityEconTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR01-CE-1: CityBuildMenuFormatters scales catalog pagination, district candidates, and compact summary under HighCapacity while keeping legacy defaults", () =>
        {
            var view = MakeBaseView(worldWidth: 20, worldHeight: 20);
            var city = MakeCity(settlementGuid: 1585UL, name: "Memphis", terrIdx: 0);
            view.Settlements.Add(city);
            view.Map.ExploredTerritories.Add(MakeOwnTerritory(0, 1585UL));

            string[] realInfras =
            {
                "Infrastructure_Food_Family01_01", "Infrastructure_Food_Family02_01", "Infrastructure_Food_Family03_01",
                "Infrastructure_Food_Family04_01", "Infrastructure_Industry_Family01_01", "Infrastructure_Industry_Family02_01",
                "Infrastructure_Industry_Family03_01", "Infrastructure_Industry_Family04_01", "Infrastructure_Money_Family01_01",
                "Infrastructure_Money_Family02_01", "Infrastructure_Money_Family03_01", "Infrastructure_Money_Family04_01",
                "Infrastructure_PublicOrder_Family04_01", "Infrastructure_Science_Family01_01", "Infrastructure_Science_Family02_01",
                "Infrastructure_Science_Family03_01", "Infrastructure_Science_Family04_01", "Infrastructure_Money_Family05_01"
            };
            for (int i = 0; i < realInfras.Length; i++)
            {
                city.AvailableConstructions.Add(new AvailableConstructionDto
                {
                    DefinitionName = realInfras[i],
                    LocalizedName = realInfras[i],
                    Category = "Infrastructure",
                    IsAvailable = true,
                    ProductionCost = 100f + i * 25f,
                    ExactTurnsToBuild = 1,
                    BuyoutWithMoneyCost = 350f + i * 80f,
                    ImmediateCityGainLines = new List<PropertyBreakdownLineDto> { new() { Label = "Industry", Gain = 4f + i } }
                });
            }

            Assert(EnginePanelInspector.ResolveCatalogPageSize(18) == EnginePanelInspector.DefaultCatalogPageSize,
                "Default ResolveCatalogPageSize must remain 15.");
            Assert(EnginePanelInspector.ResolveCatalogPageSize(18, explicitPageSize: 0, highCapacity: true) == 18,
                "HighCapacity ResolveCatalogPageSize must fit all 18 items on one page.");
            Assert(EnginePanelInspector.ResolveCatalogPageSize(0, highCapacity: true) == EnginePanelInspector.DefaultCatalogPageSize,
                "HighCapacity ResolveCatalogPageSize with 0 items must stay >= DefaultCatalogPageSize.");
            Assert(EnginePanelInspector.ResolveCatalogPageSize(18, explicitPageSize: 6, highCapacity: true) == 6,
                "Explicit positive pageSize must override HighCapacity.");

            string legacyP1 = EnginePanelInspector.FormatCitySelectableBuildMenu(city, view, maxCandidatesPerDistrict: 2, categoryFilter: "infra", compactMode: true, pageNumber: 1);
            string legacyP2 = EnginePanelInspector.FormatCitySelectableBuildMenu(city, view, maxCandidatesPerDistrict: 2, categoryFilter: "infra", compactMode: true, pageNumber: 2);
            string hiCapP1 = EnginePanelInspector.FormatCitySelectableBuildMenu(city, view, maxCandidatesPerDistrict: null, categoryFilter: "infra", compactMode: true, pageNumber: 1, highCapacity: true);
            string customP3 = EnginePanelInspector.FormatCitySelectableBuildMenu(city, view, maxCandidatesPerDistrict: null, categoryFilter: "infra", compactMode: true, pageNumber: 3, highCapacity: false, pageSize: 6);

            Assert(legacyP1.Contains("Page 1/2", StringComparison.Ordinal) &&
                   !legacyP1.Contains("Infrastructure_Money_Family05_01", StringComparison.Ordinal) &&
                   legacyP2.Contains("Page 2/2", StringComparison.Ordinal) &&
                   legacyP2.Contains("Infrastructure_Money_Family05_01", StringComparison.Ordinal),
                "Legacy 6-arg pagination must stay pinned to 15 items per page.");
            Assert(hiCapP1.Contains("Page 1/1", StringComparison.Ordinal) &&
                   hiCapP1.Contains("Infrastructure_Food_Family01_01", StringComparison.Ordinal) &&
                   hiCapP1.Contains("Infrastructure_Money_Family05_01", StringComparison.Ordinal),
                "HighCapacity build catalog must expose all 18 infrastructures on Page 1/1.");
            Assert(customP3.Contains("Page 3/3", StringComparison.Ordinal) &&
                   customP3.Contains("Infrastructure_Money_Family05_01", StringComparison.Ordinal),
                "Explicit pageSize=6 must paginate 18 items into 3 pages.");

            // District candidate coords & compact build summary caps (default 8/7/6 vs HighCapacity unlimited).
            var sumView = MakeBaseView(worldWidth: 20, worldHeight: 20);
            var sumCity = MakeCity(settlementGuid: 1586UL, name: "Thebes", terrIdx: 0);
            sumView.Settlements.Add(sumCity);
            sumView.Map.ExploredTerritories.Add(MakeOwnTerritory(0, 1586UL));
            var tiles = new List<DistrictPlacementOptionDto>();
            for (int x = 1; x <= 8; x++)
            {
                int ti = 2 * 20 + x;
                sumView.Map.ExploredHexTiles.Add(MakeLandHex(ti, x, 2, 0));
                tiles.Add(new DistrictPlacementOptionDto { TileIndex = ti, Column = x, Row = 2, TerritoryIndex = 0 });
            }
            for (int d = 1; d <= 10; d++)
            {
                sumCity.AvailableConstructions.Add(new AvailableConstructionDto
                {
                    DefinitionName = $"Extension_Custom_D{d:00}",
                    LocalizedName = $"District{d:00}",
                    Category = "Extension",
                    IsPositionable = true,
                    IsAvailable = true,
                    ProductionCost = 100f + d,
                    ExactTurnsToBuild = 2,
                    ValidPlacementTileOrder = "EngineFimsSorted",
                    ValidPlacementTiles = new List<DistrictPlacementOptionDto>(tiles),
                    ValidPlacementTilesTotalCount = tiles.Count,
                    ValidPlacementTilesTruncated = false
                });
            }
            for (int inf = 1; inf <= 9; inf++)
            {
                sumCity.AvailableConstructions.Add(new AvailableConstructionDto
                {
                    DefinitionName = $"Infrastructure_Custom_I{inf:00}",
                    LocalizedName = $"Infra{inf:00}",
                    Category = "Infrastructure",
                    IsAvailable = true,
                    ProductionCost = 80f + inf,
                    ExactTurnsToBuild = 1
                });
            }
            for (int u = 1; u <= 8; u++)
            {
                sumCity.AvailableConstructions.Add(new AvailableConstructionDto
                {
                    DefinitionName = $"Unit_Custom_U{u:00}",
                    LocalizedName = $"Unit{u:00}",
                    Category = "Unit",
                    IsAvailable = true,
                    ProductionCost = 60f + u,
                    ExactTurnsToBuild = 1
                });
            }

            string legacyCompactDist = EnginePanelInspector.FormatCitySelectableBuildMenu(sumCity, sumView, maxCandidatesPerDistrict: 5, categoryFilter: "districts", compactMode: true);
            string hiCapCompactDist = EnginePanelInspector.FormatCitySelectableBuildMenu(sumCity, sumView, maxCandidatesPerDistrict: null, categoryFilter: "districts", compactMode: true, pageNumber: 0, highCapacity: true);
            string hiCapExplicit5Dist = EnginePanelInspector.FormatCitySelectableBuildMenu(sumCity, sumView, maxCandidatesPerDistrict: 5, categoryFilter: "districts", compactMode: true, pageNumber: 0, highCapacity: true);
            Assert(legacyCompactDist.Contains("+6 more; use map_city", StringComparison.Ordinal),
                "Legacy compact catalog must clamp maxCandidatesPerDistrict=5 to 2.");
            Assert(hiCapCompactDist.Contains("(8,2)", StringComparison.Ordinal) && !hiCapCompactDist.Contains("more; use map_city", StringComparison.Ordinal),
                "HighCapacity compact catalog with null limit must emit all 8 placement coords.");
            Assert(hiCapExplicit5Dist.Contains("(5,2)", StringComparison.Ordinal) && hiCapExplicit5Dist.Contains("+3 more; use map_city", StringComparison.Ordinal),
                "HighCapacity compact catalog must honor explicit maxCandidatesPerDistrict=5 without clamping down to 2.");

            string legacySum = EnginePanelInspector.FormatCityCompactBuildSummary(sumCity, sumView);
            string hiCapSum = EnginePanelInspector.FormatCityCompactBuildSummary(sumCity, sumView, highCapacity: true);
            string customSum = EnginePanelInspector.FormatCityCompactBuildSummary(sumCity, sumView, highCapacity: false, maxDistricts: 9, maxInfras: 8, maxUnits: 7);
            Assert(legacySum.Contains("+2 more", StringComparison.Ordinal) &&
                   !legacySum.Contains("Extension_Custom_D10", StringComparison.Ordinal) &&
                   !legacySum.Contains("Infrastructure_Custom_I09", StringComparison.Ordinal) &&
                   !legacySum.Contains("Unit_Custom_U08", StringComparison.Ordinal),
                "Legacy compact build summary must preserve 8/7/6 default caps.");
            Assert(!hiCapSum.Contains("more", StringComparison.Ordinal) &&
                   hiCapSum.Contains("Extension_Custom_D10", StringComparison.Ordinal) &&
                   hiCapSum.Contains("Infrastructure_Custom_I09", StringComparison.Ordinal) &&
                   hiCapSum.Contains("Unit_Custom_U08", StringComparison.Ordinal),
                "HighCapacity compact build summary must show all 10 districts, 9 infras, and 8 units.");
            Assert(customSum.Contains("Extension_Custom_D09", StringComparison.Ordinal) &&
                   !customSum.Contains("Extension_Custom_D10", StringComparison.Ordinal) &&
                   customSum.Contains("+1 more", StringComparison.Ordinal),
                "Explicit compact summary limits must be honored.");
        });

        run("SR01-CE-2: TreasuryReading.FormatTopMilitaryUpkeepRollup scales past 6 under HighCapacity/explicit limit with strict seat isolation", () =>
        {
            var view = MakeBaseView(worldWidth: 20, worldHeight: 20);
            view.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new() { ArmyGuid = 33417UL, OwnerEmpireIndex = 0, Column = 73, Row = 8, UnitsTotalCount = 8, Upkeep = 1080f, UpkeepExact = 1080m },
                new() { ArmyGuid = 33418UL, OwnerEmpireIndex = 0, Column = 70, Row = 12, UnitsTotalCount = 6, Upkeep = 720.5f, UpkeepExact = 720.5m },
                new() { ArmyGuid = 33419UL, OwnerEmpireIndex = 0, Column = 61, Row = 4, UnitsTotalCount = 4, Upkeep = 400f, UpkeepExact = 400m },
                new() { ArmyGuid = 33420UL, OwnerEmpireIndex = 0, Column = 52, Row = 9, UnitsTotalCount = 2, Upkeep = 150f, UpkeepExact = 150m },
                new() { ArmyGuid = 33421UL, OwnerEmpireIndex = 0, Column = 40, Row = 2, UnitsTotalCount = 1, Upkeep = 60f, UpkeepExact = 60m },
                new() { ArmyGuid = 33422UL, OwnerEmpireIndex = 0, Column = 10, Row = 10, UnitsTotalCount = 1, Upkeep = 0f, UpkeepExact = 0m },
                new() { ArmyGuid = 33423UL, OwnerEmpireIndex = 0, Column = 11, Row = 11, UnitsTotalCount = 1, Upkeep = null, UpkeepExact = null },
                new() { ArmyGuid = 99901UL, OwnerEmpireIndex = 1, Column = 99, Row = 99, UnitsTotalCount = 8, Upkeep = 9999f, UpkeepExact = 9999m }
            };
            view.Military.OwnSquadrons = new List<SquadronCompleteState>
            {
                new() { SquadronGuid = 44001UL, OwnerEmpireIndex = 0, Column = 12, Row = 5, UnitCount = 4, Upkeep = 840f, UpkeepExact = 840m },
                new() { SquadronGuid = 44002UL, OwnerEmpireIndex = 0, Column = 15, Row = 7, UnitCount = 2, Upkeep = 315f, UpkeepExact = 315m },
                new() { SquadronGuid = 44003UL, OwnerEmpireIndex = 0, Column = 19, Row = 3, UnitCount = 1, Upkeep = 90f, UpkeepExact = 90m },
                new() { SquadronGuid = 99902UL, OwnerEmpireIndex = 2, Column = 88, Row = 88, UnitCount = 4, Upkeep = 8888f, UpkeepExact = 8888m }
            };

            string legacy = TreasuryReading.FormatTopMilitaryUpkeepRollup(view);
            string explicit7 = TreasuryReading.FormatTopMilitaryUpkeepRollup(view, maxEntries: 7, highCapacity: false);
            string hiCap = TreasuryReading.FormatTopMilitaryUpkeepRollup(view, maxEntries: null, highCapacity: true);

            Assert(legacy.EndsWith(", +2 more", StringComparison.Ordinal) && !legacy.Contains("33421", StringComparison.Ordinal) && !legacy.Contains("44003", StringComparison.Ordinal),
                "Default upkeep rollup must preserve Top 6 + '+2 more'.");
            Assert(explicit7.EndsWith(", +1 more", StringComparison.Ordinal) && explicit7.Contains("44003", StringComparison.Ordinal) && !explicit7.Contains("33421", StringComparison.Ordinal),
                "Explicit maxEntries=7 must show 7 entries + '+1 more'.");
            Assert(!hiCap.Contains("more", StringComparison.Ordinal) &&
                   hiCap.Contains("sum=`-3655.5/t` across 5 armies/3 squadrons", StringComparison.Ordinal) &&
                   hiCap.Contains("44003", StringComparison.Ordinal) &&
                   hiCap.Contains("33421", StringComparison.Ordinal) &&
                   !hiCap.Contains("33422", StringComparison.Ordinal) &&
                   !hiCap.Contains("33423", StringComparison.Ordinal) &&
                   !hiCap.Contains("99901", StringComparison.Ordinal) &&
                   !hiCap.Contains("99902", StringComparison.Ordinal),
                "HighCapacity upkeep rollup must show all 8 own positive formations with zero foreign/zero/null leakage.");
        });

        run("SR01-CE-3: LiveMapDatabase.ExecuteMapCity placement pagination scales past 24 under HighCapacity/explicit pageSize", () =>
        {
            const int width = 20;
            const int height = 10;
            var view = MakeBaseView(width, height);
            var city = MakeCity(settlementGuid: 901UL, name: "Babylon", terrIdx: 0);
            view.Settlements.Add(city);
            view.Map.ExploredTerritories.Add(MakeOwnTerritory(0, 901UL));

            var options = new List<DistrictPlacementOptionDto>();
            for (int i = 0; i < 30; i++)
            {
                int col = i % 10;
                int row = 1 + (i / 10);
                int ti = row * width + col;
                view.Map.ExploredHexTiles.Add(MakeLandHex(ti, col, row, 0));
                options.Add(new DistrictPlacementOptionDto { TileIndex = ti, Column = col, Row = row, TerritoryIndex = 0 });
            }
            city.AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Industry",
                LocalizedName = "Makers Quarter",
                Category = "Extension",
                IsPositionable = true,
                IsAvailable = true,
                ProductionCost = 120f,
                ExactTurnsToBuild = 2,
                ValidPlacementTileOrder = "EngineFimsSorted",
                ValidPlacementTiles = options,
                ValidPlacementTilesTotalCount = options.Count,
                ValidPlacementTilesTruncated = false
            });

            string legacyP1 = LiveMapDatabase.ExecuteMapCity(view, "901", "Extension_Base_Industry", compact: true, freeOnly: false, live: null, page: 1);
            string legacyP3 = LiveMapDatabase.ExecuteMapCity(view, "901", "Extension_Base_Industry", compact: true, freeOnly: false, live: null, page: 3);
            string hiCapP1 = LiveMapDatabase.ExecuteMapCity(view, "901", "Extension_Base_Industry", compact: true, freeOnly: false, live: null, page: 1, pageSize: null, highCapacity: true);
            string hiCapP2 = LiveMapDatabase.ExecuteMapCity(view, "901", "Extension_Base_Industry", compact: true, freeOnly: false, live: null, page: 2, pageSize: null, highCapacity: true);
            string customP3 = LiveMapDatabase.ExecuteMapCity(view, "901", "Extension_Base_Industry", compact: true, freeOnly: false, live: null, page: 3, pageSize: 10, highCapacity: false);

            Assert(legacyP1.Contains("Placement page 1/2", StringComparison.Ordinal) &&
                   legacyP1.Contains("next page=2", StringComparison.Ordinal) &&
                   !legacyP1.Contains("`(9,3)`", StringComparison.Ordinal) &&
                   legacyP3.StartsWith("ERROR [InvalidPage]", StringComparison.Ordinal),
                "Default ExecuteMapCity must preserve 24-per-page pagination.");
            Assert(!hiCapP1.Contains("Placement page", StringComparison.Ordinal) &&
                   hiCapP1.Contains("`(0,1)`", StringComparison.Ordinal) &&
                   hiCapP1.Contains("`(9,3)`", StringComparison.Ordinal) &&
                   hiCapP2.StartsWith("ERROR [InvalidPage]", StringComparison.Ordinal),
                "HighCapacity ExecuteMapCity must emit all 30 placement candidates on page 1.");
            Assert(customP3.Contains("Placement page 3/3", StringComparison.Ordinal) &&
                   customP3.Contains("`(9,3)`", StringComparison.Ordinal),
                "Explicit pageSize=10 must split 30 placement candidates into 3 pages.");
        });

        run("SR01-CE-4: BoroughImpact.Describe sole-neighbor warning scales past 6 under HighCapacity/explicit maxAffectedSites", () =>
        {
            const int width = 12;
            const int height = 12;
            var view = MakeBaseView(width, height);
            var city = MakeCity(settlementGuid: 700UL, name: "Ur", terrIdx: 0);
            view.Settlements.Add(city);
            view.Map.ExploredTerritories.Add(MakeOwnTerritory(0, 700UL));

            int tileA = 4 * width + 4;
            int tileB = 4 * width + 5;
            var tileByIdx = new Dictionary<int, HexTileCompleteState>();
            for (int r = 0; r < height; r++)
            {
                for (int c = 0; c < width; c++)
                {
                    int ti = r * width + c;
                    var hex = MakeLandHex(ti, c, r, 0);
                    if (ti == tileA) hex.DistrictName = "Extension_Base_Food";
                    if (ti == tileB) hex.DistrictName = "Extension_Base_Industry";
                    tileByIdx[ti] = hex;
                    view.Map.ExploredHexTiles.Add(hex);
                }
            }
            for (int r = 0; r < height; r++)
            {
                for (int c = 0; c < width; c++)
                {
                    int ti = r * width + c;
                    var hex = tileByIdx[ti];
                    foreach (var (nc, nr, dir) in OddROffsetNeighbors(c, r))
                    {
                        if (nc < 0 || nc >= width || nr < 0 || nr >= height) continue;
                        int nti = nr * width + nc;
                        hex.Neighbors.Add(new HexNeighborEdgeDto { Direction = dir, TileIndex = nti, Column = nc, Row = nr });
                    }
                }
            }

            // Two adjacent borough districts (A extends, B does not) touch exactly 8 empty sole-neighbor sites.
            var affectedTiles = OddROffsetNeighbors(4, 4)
                .Concat(OddROffsetNeighbors(5, 4))
                .Select(n => n.Row * width + n.Col)
                .Distinct()
                .Where(ti => ti != tileA && ti != tileB)
                .OrderBy(ti => ti)
                .ToList();
            Assert(affectedTiles.Count == 8, $"Expected 8 unique neighbor sites around 2-hex borough, got {affectedTiles.Count}.");

            city.Districts.Add(new DistrictCompleteState { TileIndex = tileA, Column = 4, Row = 4, DistrictType = "Extension", DefinitionName = "Extension_Base_Food", AllowsBoroughExtension = true });
            city.Districts.Add(new DistrictCompleteState { TileIndex = tileB, Column = 5, Row = 4, DistrictType = "Extension", DefinitionName = "Extension_Base_Industry", AllowsBoroughExtension = false });

            var buildItem = new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Money",
                Category = "Extension",
                IsPositionable = true,
                IsAvailable = true,
                AllowsBoroughExtension = false
            };
            var foodItem = new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Food",
                Category = "Extension",
                IsPositionable = true,
                IsAvailable = true,
                AllowsBoroughExtension = true,
                ValidPlacementTiles = affectedTiles.Select(ti => new DistrictPlacementOptionDto { TileIndex = ti, Column = ti % width, Row = ti / width, TerritoryIndex = 0 }).ToList()
            };
            city.AvailableConstructions.Add(buildItem);
            city.AvailableConstructions.Add(foodItem);

            var layout = new BoroughLayout
            {
                Groups = new List<BoroughGroup>
                {
                    new() { CanExtend = true, Sites = new List<int> { tileA, tileB }, Contributors = new List<int> { tileA } }
                },
                NeedsExtension = new List<string> { "Extension_Base_Food" },
                Unrestricted = new List<string> { "Extension_Base_Money" }
            };
            var placement = new CityPlacement(city.SettlementGuid, PlacementIdentity.For(view.Meta, city), buildItem, layout, null);
            var impact = BoroughImpact.Read(view, city, placement);
            Assert(impact != null, "BoroughImpact.Read returned null for valid 2-hex borough fixture.");

            string legacyDesc = impact!.Describe(tileA);
            string explicit7Desc = impact.Describe(tileA, maxAffectedSites: 7, highCapacity: false);
            string hiCapDesc = impact.Describe(tileA, maxAffectedSites: null, highCapacity: true);
            string lastCoord = $"({affectedTiles[7] % width},{affectedTiles[7] / width})";

            Assert(legacyDesc.Contains("8 recorded sites lose their only adjacent extendable borough", StringComparison.Ordinal) &&
                   legacyDesc.EndsWith(" …", StringComparison.Ordinal) &&
                   !legacyDesc.Contains(lastCoord, StringComparison.Ordinal),
                "Default BoroughImpact.Describe must preserve 6-site truncation with ellipsis.");
            Assert(explicit7Desc.EndsWith(" …", StringComparison.Ordinal) &&
                   explicit7Desc.Contains($"({affectedTiles[6] % width},{affectedTiles[6] / width})", StringComparison.Ordinal) &&
                   !explicit7Desc.Contains(lastCoord, StringComparison.Ordinal),
                "Explicit maxAffectedSites=7 must emit 7 sites plus ellipsis.");
            Assert(!hiCapDesc.Contains(" …", StringComparison.Ordinal) && hiCapDesc.Contains(lastCoord, StringComparison.Ordinal),
                "HighCapacity BoroughImpact.Describe must emit all 8 affected sites without ellipsis.");
        });

        run("SR01-CE-5: MapRouteLens DeepWater coord samples scale past 8/5 under HighCapacity", () =>
        {
            const int width = 20;
            const int height = 10;
            var view = MakeBaseView(width, height);
            view.Meta.BridgeVersion = "0.6.16";
            var deepIndices = new List<int>();
            var steps = new List<RouteStepDto>();
            for (int x = 1; x <= 10; x++)
            {
                int ti = 2 * width + x;
                view.Map.ExploredHexTiles.Add(new HexTileCompleteState
                {
                    TileIndex = ti,
                    Column = x,
                    Row = 2,
                    TerritoryIndex = 1,
                    VisibilityState = "LiveVisible",
                    TerrainType = "TerrainType_Ocean",
                    MovementType = "DeepWater",
                    NodeFlags = "Stoppable",
                    IsWater = true
                });
                deepIndices.Add(ti);
                steps.Add(new RouteStepDto
                {
                    StepIndex = x - 1,
                    TileIndex = ti,
                    Column = x,
                    Row = 2,
                    TurnIndex = (x + 1) / 2,
                    IsExplored = true
                });
            }
            int originTile = 2 * width;
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = originTile,
                Column = 0,
                Row = 2,
                TerritoryIndex = 1,
                VisibilityState = "LiveVisible",
                TerrainType = "TerrainType_Ocean",
                MovementType = "DeepWater",
                NodeFlags = "Stoppable",
                IsWater = true
            });
            int destTile = deepIndices[deepIndices.Count - 1];
            var army = new ArmyCompleteState
            {
                ArmyGuid = 845UL,
                OwnerEmpireIndex = 0,
                Column = 0,
                Row = 2,
                TileIndex = originTile,
                CanLostAtSea = true,
                GoToDestinationTileIndex = destTile,
                MovementSpeed = 4f
            };
            view.Military.OwnArmies.Add(army);

            var route = new RoutePreviewResponseDto
            {
                ViewerEmpireIndex = 0,
                Succeeded = true,
                ArmyGuid = 845UL,
                OriginTileIndex = originTile,
                TargetTileIndex = destTile,
                TotalSteps = steps.Count,
                TurnsRequired = 5,
                StepTileIndices = new List<int>(deepIndices),
                Steps = steps
            };

            string legacyRoute = LiveMapDatabase.FormatRoutePreview(view, army, 10, 2, route);
            string hiCapRoute = LiveMapDatabase.FormatRoutePreview(view, army, 10, 2, route, maxDeepWaterCoords: null, highCapacity: true);
            Assert(legacyRoute.Contains("(8,2), ...]", StringComparison.Ordinal) &&
                   !legacyRoute.Contains("(8,2), (9,2)", StringComparison.Ordinal),
                "Default FormatRoutePreview must cap DeepWater warning sample at 8 coordinates.");
            Assert(hiCapRoute.Contains("(10,2)]", StringComparison.Ordinal) &&
                   !hiCapRoute.Contains(", ...]", StringComparison.Ordinal),
                "HighCapacity FormatRoutePreview must emit all 10 DeepWater warning coordinates.");

            string legacyGoTo = LiveMapDatabase.FormatGoToDeepWaterHazardBanner(view, army, route);
            string hiCapGoTo = LiveMapDatabase.FormatGoToDeepWaterHazardBanner(view, army, route, maxDeepWaterCoords: null, highCapacity: true);
            Assert(legacyGoTo.Contains("(5,2), ...]", StringComparison.Ordinal) &&
                   !legacyGoTo.Contains("(5,2), (6,2)", StringComparison.Ordinal),
                "Default FormatGoToDeepWaterHazardBanner must cap DeepWater sample at 5 coordinates.");
            Assert(hiCapGoTo.Contains("(10,2)]", StringComparison.Ordinal) &&
                   !hiCapGoTo.Contains(", ...]", StringComparison.Ordinal),
                "HighCapacity FormatGoToDeepWaterHazardBanner must emit all 10 DeepWater coordinates.");
        });

        run("SR01-CE-6: Line caps, consistent EOL, zero BOM, balanced braces, strict purity, and extractor truncation audit", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap, bool ExpectLf)[] checkedFiles =
            {
                ("src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.cs", 860, true),
                ("src/HumankindArena.CliHost/Panels/TreasuryReading.cs", 400, true),
                ("src/HumankindArena.CliHost/Map/MapCityLens.cs", 968, true),
                ("src/HumankindArena.CliHost/Map/CityPlacement.cs", 1000, true),
                ("src/HumankindArena.CliHost/Map/MapRouteLens.cs", 1000, false),
                ("src/HumankindArena.Orchestrator/Tests/SR01CityEconTests.cs", 1000, true)
            };

            foreach (var (rel, cap, expectLf) in checkedFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] raw = File.ReadAllBytes(full);
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), rel + " must not contain UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                int lines = CountLines(text);
                Assert(lines <= cap, $"{rel} exceeded line cap ({lines} > {cap}).");
                if (expectLf)
                    Assert(!text.Contains('\r'), rel + " must use pure LF line endings.");
                else
                {
                    int crlf = Regex.Matches(text, "\r\n").Count;
                    int lf = text.Count(ch => ch == '\n');
                    Assert(crlf == lf, rel + " must have consistent CRLF line endings (no mixed EOL).");
                }

                string code = StripCommentsAndStrings(text);
                Assert(CountBraces(code) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"catch\s*(\([^)]*\))?\s*\{\s*\}", RegexOptions.Singleline), rel + " must not contain empty catch blocks.");
                Assert(!code.Contains("?? int.MaxValue", StringComparison.Ordinal), rel + " must not use ?? int.MaxValue.");
                if (!rel.EndsWith("SR01CityEconTests.cs", StringComparison.Ordinal))
                {
                    Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), rel + " must not introduce ?? 0 fallback.");
                    Assert(!Regex.IsMatch(code, @"(?<![=!<>])=\s*-1(?:\b)", RegexOptions.CultureInvariant), rel + " must not introduce = -1 fallback.");
                }
            }

            foreach (string extractor in new[]
            {
                "src/HumankindLLMBridge/Extractors/SettlementExpansion.cs",
                "src/HumankindLLMBridge/Extractors/DistrictPlacementDetails.cs"
            })
            {
                string src = StripCommentsAndStrings(File.ReadAllText(Path.Combine(root, extractor.Replace('/', Path.DirectorySeparatorChar))));
                Assert(!src.Contains(".Take(", StringComparison.Ordinal), extractor + " must remain free of .Take(N) truncation.");
            }
        });

        run("SR01b-CE-1 (SR01-P1-1): Reviewed deposit buyout verifies quote on Sandbox sync thread with concrete failure reasons", () =>
        {
            string root = FindRepoRoot();
            string rel = "src/HumankindLLMBridge/Orders/DepositOrders.cs";
            string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            byte[] raw = File.ReadAllBytes(full);
            Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), rel + " must not contain UTF-8 BOM.");
            string text = Encoding.UTF8.GetString(raw);
            Assert(!text.Contains('\r') && CountLines(text) <= 960, rel + " must be pure LF and <= 960 lines.");
            string code = StripCommentsAndStrings(text);
            Assert(CountBraces(code) == 0 && !Regex.IsMatch(code, @"catch\s*(\([^)]*\))?\s*\{\s*\}", RegexOptions.Singleline),
                rel + " must have balanced braces and zero empty catch blocks.");
            Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant) &&
                   !code.Contains("?? int.MaxValue", StringComparison.Ordinal),
                rel + " must stay strict-gate clean.");

            int buyStart = text.IndexOf("private static GameActionResultDto BuyAvailableConstruction(", StringComparison.Ordinal);
            Assert(buyStart > 0, "BuyAvailableConstruction not found in DepositOrders.cs.");
            string buyBody = text.Substring(buyStart);
            Assert(buyBody.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal) &&
                   buyBody.Contains("if (review==null)", StringComparison.Ordinal) &&
                   buyBody.Contains("DepositReviewChanged:", StringComparison.Ordinal) &&
                   buyBody.Contains("DepositOptionNotFound:", StringComparison.Ordinal) &&
                   buyBody.Contains("DepositSyncDispatchUnavailable:", StringComparison.Ordinal) &&
                   buyBody.Contains("DepositTurnOrOwnerMismatch:", StringComparison.Ordinal) &&
                   buyBody.Contains("if (insideOrderCheck && reason!=null)checkIssue=reason;", StringComparison.Ordinal),
                "BuyAvailableConstruction must execute reviewed deposit quotes on the Sandbox sync thread and surface concrete reasons instead of bare SelectionUnconfirmed.");
            Assert(Regex.Matches(StripCommentsAndStrings(buyBody), @"IsPositionable\s*!=\s*\(\s*tile\s*>=\s*0\s*\)").Count >= 2 &&
                   Regex.Matches(StripCommentsAndStrings(buyBody), @"IsDirectBuyoutChannelAllowedOnLiveSettlement\s*\(").Count >= 2,
                "BuyAvailableConstruction must preserve positionable and channel legality gates on both review and non-review paths.");

            // Behavioral hash proof: off-sync ReadDepositPurchaseDetails omits sync-gated fields, causing Review mismatch.
            var syncQuote = new DepositDevelopmentOptionDto
            {
                TileIndex = 1138,
                DepositIndex = 17,
                TerritoryIndex = 29,
                ResourceName = "Strategic02",
                ExtractorDefinitionName = "Extension_Base_Strategic02",
                AlreadyExtracted = false,
                CanBuyWithMoney = true,
                CanBuyWithInfluence = false,
                CanBuyWithPopulation = true,
                CanAffordMoney = false,
                CanAffordInfluence = false,
                CanAffordPopulation = true,
                IsPlacementValid = true,
                PopulationCost = 1f,
                MoneyInstantCost = 35f,
                MoneyBuyoutCost = 70f,
                MoneyTotalCost = 105f,
                MoneyTotalExact = 105m,
                CatalogMatchCount = 1,
                SimulationCatalogMatchCount = 1
            };
            var offSyncQuote = new DepositDevelopmentOptionDto
            {
                TileIndex = 1138,
                DepositIndex = 17,
                TerritoryIndex = 29,
                ResourceName = "Strategic02",
                ExtractorDefinitionName = "Extension_Base_Strategic02",
                AlreadyExtracted = false,
                MoneyInstantCost = 35f,
                MoneyBuyoutCost = 70f,
                CatalogMatchCount = 1,
                SimulationCatalogMatchCount = 1
            };
            string reviewHash = OutpostPurchase.Review(3, 93, 2949UL, syncQuote, "Population");
            string offSyncHash = OutpostPurchase.Review(3, 93, 2949UL, offSyncQuote, "Population");
            string replayedSyncHash = OutpostPurchase.Review(3, 93, 2949UL, syncQuote, "Population");
            Assert(reviewHash.Length == 64 && reviewHash == replayedSyncHash && reviewHash != offSyncHash,
                "OutpostPurchase.Review must match identical sync-thread quote and diverge from off-sync quote missing CanBuyWith*/CanAfford*/IsPlacementValid.");
        });
    }

    private static EmpireCompleteHumanView MakeBaseView(int worldWidth, int worldHeight) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            BridgeVersion = "0.6.20",
            GameId = "sr01-test",
            LoadId = "sr01-load",
            Turn = 120,
            SandboxFrame = 42,
            WorldWidth = worldWidth,
            WorldHeight = worldHeight,
            WorldWrap = false,
            EmpireIndex = 0,
            NumberOfMajorEmpires = 4
        },
        Map = new MapVisionState
        {
            HexTilesIncluded = true,
            TotalWorldTiles = worldWidth * worldHeight,
            ExploredTerritories = new List<TerritoryCompleteState>(),
            ExploredHexTiles = new List<HexTileCompleteState>()
        },
        Economy = new EconomyAndResourcesState(),
        Military = new MilitaryCompleteState
        {
            OwnArmies = new List<ArmyCompleteState>(),
            OwnSquadrons = new List<SquadronCompleteState>(),
            VisibleForeignArmies = new List<ArmyCompleteState>()
        },
        Settlements = new List<SettlementCompleteState>(),
        WondersAndProjects = new WondersAndProjectsState(),
        EraAndCulture = new EraAndCultureState(),
        Technology = new TechnologyCompleteState(),
        Diplomacy = new DiplomacyCompleteState(),
        EventsAndNotifications = new EventsAndNotificationsState()
    };

    private static SettlementCompleteState MakeCity(ulong settlementGuid, string name, int terrIdx) => new()
    {
        SettlementGuid = settlementGuid,
        Name = name,
        Status = "City",
        IsAbleToProduce = true,
        MainTerritoryIndex = terrIdx,
        AttachedTerritoryIndices = new List<int>(),
        Yields = new FimsDto { Food = 10f, Industry = 60f, Money = 20f, Science = 15f, Stability = 80f },
        AvailableConstructions = new List<AvailableConstructionDto>(),
        BuiltInfrastructures = new List<BuiltInfrastructureDto>(),
        ConstructionQueue = new List<QueuedConstructionDto>(),
        Districts = new List<DistrictCompleteState>()
    };

    private static TerritoryCompleteState MakeOwnTerritory(int index, ulong settlementGuid) => new()
    {
        TerritoryIndex = index,
        Name = $"Terr_{index}",
        OwnerEmpireIndex = 0,
        SettlementGuid = settlementGuid,
        Claimed = true
    };

    private static HexTileCompleteState MakeLandHex(int tileIndex, int col, int row, int terrIdx) => new()
    {
        TileIndex = tileIndex,
        Column = col,
        Row = row,
        TerritoryIndex = terrIdx,
        VisibilityState = "LiveVisible",
        TerrainType = "TerrainType_Grassland",
        MovementType = "Ground",
        NodeFlags = "Stoppable",
        IsWater = false,
        Neighbors = new List<HexNeighborEdgeDto>()
    };

    private static IEnumerable<(int Col, int Row, string Dir)> OddROffsetNeighbors(int col, int row)
    {
        bool odd = (row & 1) == 1;
        yield return (col - 1, row, "W");
        yield return (col + 1, row, "E");
        if (odd)
        {
            yield return (col, row - 1, "NW");
            yield return (col + 1, row - 1, "NE");
            yield return (col, row + 1, "SW");
            yield return (col + 1, row + 1, "SE");
        }
        else
        {
            yield return (col - 1, row - 1, "NW");
            yield return (col, row - 1, "NE");
            yield return (col - 1, row + 1, "SW");
            yield return (col, row + 1, "SE");
        }
    }

    private static int CountLines(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int count = text.Count(ch => ch == '\n');
        return text.EndsWith('\n') ? count : count + 1;
    }

    private static int CountBraces(string code)
    {
        int depth = 0;
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            else if (code[i] == '}') depth--;
        }
        return depth;
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR01-CityEcon assertion failed: " + message);
    }
}
