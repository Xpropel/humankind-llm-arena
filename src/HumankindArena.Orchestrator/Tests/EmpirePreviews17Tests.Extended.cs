using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static partial class EmpirePreviews17Tests
{
    private const ulong OwnEmpireGuid = 77UL, ForeignEmpireGuid = 88UL;
    private const ulong OwnDistrictGuid = 201UL, ForeignVisibleDistrictGuid = 202UL, ForeignFoggedDistrictGuid = 203UL;
    private const ulong OwnArmyGuid = 301UL, ForeignArmyGuid = 399UL;
    private const ulong OwnSquadronGuid = 401UL;
    private const ulong OwnLandUnitGuid = 501UL, OwnAirUnitGuid = 502UL, ForeignUnitGuid = 599UL;
    private const int ForeignExploredTerritory = 8;
    private const int OwnDepositTile = 11, ForeignVisibleDepositTile = 12, ForeignFoggedDepositTile = 13, EmptyOwnTile = 10;

    private static void RunExtendedTests()
    {
        TestExtendedSelectorParsing();
        TestExtendedCanQueryAndSafeResponseGuards();
        TestExtendedFormatAndLiveReadAsyncEndToEnd();
    }

    private static EmpireCompleteHumanView BuildExtendedView(int frame = BaseFrame)
    {
        var (v, _, _, _, _) = BuildView(frame);
        v.Meta.EmpireGuid = OwnEmpireGuid;

        v.Settlements[0].Districts.Add(new DistrictCompleteState
        {
            DistrictGuid = OwnDistrictGuid,
            DefinitionName = "Extension_Base_Food",
            TileIndex = EmptyOwnTile,
            Column = 10,
            Row = 0
        });

        v.Map.ExploredTerritories[0].ExploredResourceDeposits.Add(new ResourceDepositDto
        {
            DepositIndex = 1,
            ResourceName = "Horses",
            TileIndex = OwnDepositTile,
            Column = 11,
            Row = 0,
            TerritoryIndex = ExploredTerritory,
            OwnerEmpireIndex = Seat,
            ExtractorStateKnown = true
        });

        v.Map.ExploredTerritories.Add(new TerritoryCompleteState
        {
            TerritoryIndex = ForeignExploredTerritory,
            Name = "Assyria",
            OwnerEmpireIndex = KnownPeer,
            SettlementGuid = ForeignCity,
            ExploredResourceDeposits = new List<ResourceDepositDto>
            {
                new()
                {
                    DepositIndex = 2,
                    ResourceName = "Copper",
                    TileIndex = ForeignVisibleDepositTile,
                    Column = 12,
                    Row = 0,
                    TerritoryIndex = ForeignExploredTerritory,
                    OwnerEmpireIndex = KnownPeer,
                    ExtractorStateKnown = true
                },
                new()
                {
                    DepositIndex = 3,
                    ResourceName = "Iron",
                    TileIndex = ForeignFoggedDepositTile,
                    Column = 13,
                    Row = 0,
                    TerritoryIndex = ForeignExploredTerritory,
                    OwnerEmpireIndex = KnownPeer,
                    ExtractorStateKnown = false
                }
            }
        });

        v.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = ForeignVisibleDepositTile,
            Column = 12,
            Row = 0,
            TerritoryIndex = ForeignExploredTerritory,
            VisibilityState = "LiveVisible",
            VisibleDistrictGuid = ForeignVisibleDistrictGuid
        });
        v.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = ForeignFoggedDepositTile,
            Column = 13,
            Row = 0,
            TerritoryIndex = ForeignExploredTerritory,
            VisibilityState = "ExploredFogged",
            VisibleDistrictGuid = ForeignFoggedDistrictGuid
        });

        v.Military.OwnArmies.Add(new ArmyCompleteState
        {
            ArmyGuid = OwnArmyGuid,
            OwnerEmpireIndex = Seat,
            Name = "Royal Guard",
            TileIndex = EmptyOwnTile,
            Units = new List<UnitCompleteState>
            {
                new() { UnitGuid = OwnLandUnitGuid, DefinitionName = "Unit_Era1_Warrior" }
            }
        });
        v.Military.OwnSquadrons.Add(new SquadronCompleteState
        {
            SquadronGuid = OwnSquadronGuid,
            OwnerEmpireIndex = Seat,
            Name = "First Wing",
            TileIndex = EmptyOwnTile,
            Units = new List<UnitCompleteState>
            {
                new() { UnitGuid = OwnAirUnitGuid, DefinitionName = "Unit_Era5_Fighter" }
            }
        });
        v.Military.VisibleForeignArmies.Add(new ArmyCompleteState
        {
            ArmyGuid = ForeignArmyGuid,
            OwnerEmpireIndex = KnownPeer,
            Name = "Enemy Host",
            TileIndex = ForeignVisibleDepositTile,
            Units = new List<UnitCompleteState>
            {
                new() { UnitGuid = ForeignUnitGuid, DefinitionName = "Unit_Era1_Scout" }
            }
        });

        return v;
    }

    private static void TestExtendedSelectorParsing()
    {
        Check(LiveEmpirePreviewPanel.TryParseSelector("cities", "101:prop:FoodNet", out var p1) &&
              p1 != null && p1.Kind == EmpirePreviewChecks.PropertyBreakdownKind &&
              p1.EntityGuid == 101UL && p1.PropertyName == "FoodNet" && p1.SubPropertyName == null,
            "cities prop selector must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("settlements", "101:prop:PublicOrder:PublicOrderNet", out var p1b) &&
              p1b != null && p1b.Kind == EmpirePreviewChecks.PropertyBreakdownKind &&
              p1b.EntityGuid == 101UL && p1b.PropertyName == "PublicOrder" && p1b.SubPropertyName == "PublicOrderNet",
            "settlements prop selector with sub-property must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("economy", "prop:MoneyNet", out var p1c) &&
              p1c != null && p1c.Kind == EmpirePreviewChecks.PropertyBreakdownKind &&
              !p1c.EntityGuid.HasValue && p1c.PropertyName == "MoneyNet",
            "economy prop selector must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("cities", "101:district_fail:Extension_Base_Food:10,11", out var p2) &&
              p2 != null && p2.Kind == EmpirePreviewChecks.DistrictFailuresKind &&
              p2.SettlementGuid == 101UL && p2.DefinitionName == "Extension_Base_Food" &&
              p2.TileIndices != null && p2.TileIndices.SequenceEqual(new[] { 10, 11 }),
            "cities district_fail selector must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("cities", "101:fortification:201", out var p3) &&
              p3 != null && p3.Kind == EmpirePreviewChecks.FortificationBreakdownKind &&
              p3.SettlementGuid == 101UL && p3.DistrictGuid == 201UL,
            "cities fortification selector must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("economy", "deposit:11", out var p4) &&
              p4 != null && p4.Kind == EmpirePreviewChecks.DepositExtractionKind && p4.TileIndex == 11,
            "economy deposit selector must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("economy", "trade_node:7", out var p5) &&
              p5 != null && p5.Kind == EmpirePreviewChecks.TradeRoadsKind && p5.TerritoryIndex == 7,
            "economy trade_node selector must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("diplomacy", "minor:5:tendency:Order", out var p6a) &&
              p6a != null && p6a.Kind == EmpirePreviewChecks.MinorTendencyKind &&
              p6a.MinorEmpireIndex == 5 && p6a.AxisName == "Order",
            "diplomacy minor tendency selector must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("minors", "minor:5:treaty:tradingcharter", out var p6b) &&
              p6b != null && p6b.Kind == EmpirePreviewChecks.MinorTreatyEffectsKind &&
              p6b.MinorEmpireIndex == 5 && p6b.MinorTreatyName == "tradingcharter",
            "Keep the requested treaty until the seat catalogue can bind its spelling.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("military", "unit_props:501", out var p7a) &&
              p7a != null && p7a.Kind == EmpirePreviewChecks.UnitPropertiesKind &&
              p7a.UnitGuid == 501UL && p7a.DefinitionName == null,
            "military unit_props selector must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("military", "unit_def:Unit_Era1_Warrior", out var p7b) &&
              p7b != null && p7b.Kind == EmpirePreviewChecks.UnitPropertiesKind &&
              !p7b.UnitGuid.HasValue && p7b.DefinitionName == "Unit_Era1_Warrior" && !p7b.SettlementGuid.HasValue,
            "military unit_def selector without city must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("military", "unit_def:Unit_Era1_Warrior:101", out var p7c) &&
              p7c != null && p7c.Kind == EmpirePreviewChecks.UnitPropertiesKind &&
              p7c.DefinitionName == "Unit_Era1_Warrior" && p7c.SettlementGuid == 101UL && p7c.ContextGuid == 101UL,
            "military unit_def selector with city must parse.");

        Check(LiveEmpirePreviewPanel.TryParseSelector("military", "veterancy:501", out var p8) &&
              p8 != null && p8.Kind == EmpirePreviewChecks.UnitVeterancyKind && p8.UnitGuid == 501UL,
            "military veterancy selector must parse.");

        foreach (string tab in new[] { "empire", "cities", "settlements", "military" })
        {
            Check(LiveEmpirePreviewPanel.TryParseSelector(tab, "status_fx:101", out var p9) &&
                  p9 != null && p9.Kind == EmpirePreviewChecks.StatusEffectsKind && p9.EntityGuid == 101UL,
                $"{tab} status_fx selector must parse.");
        }

        (string? Tab, string? Target)[] invalid =
        {
            ("cities", "0:prop:FoodNet"), ("cities", "101:prop:"), ("cities", "101:prop:FoodNet:Has Space"),
            ("economy", "prop:"), ("economy", "prop:Has Space"),
            ("cities", "101:district_fail:Ext:"), ("cities", "101:district_fail:Ext:10,"),
            ("cities", "101:district_fail:Ext:10,10"), ("cities", "101:district_fail:Ext:-1"),
            ("cities", "101:fortification:0"), ("cities", "0:fortification:201"),
            ("economy", "deposit:-1"), ("economy", "trade_node:-1"),
            ("diplomacy", "minor:-1:tendency:Order"), ("diplomacy", "minor:5:tendency:"),
            ("minors", "minor:5:treaty:"), ("minors", "minor:5:treaty:not a key"),
            ("military", "unit_props:0"), ("military", "unit_def:"), ("military", "unit_def:Unit_X:0"),
            ("military", "veterancy:0"), ("empire", "status_fx:0"), ("economy", "status_fx:101"),
            ("diplomacy", "unit_props:501")
        };

        foreach (var (tab, target) in invalid)
        {
            Check(!LiveEmpirePreviewPanel.TryParseSelector(tab, target, out var bad) && bad == null,
                $"Invalid extended selector ({tab ?? "null"}, {target ?? "null"}) must be rejected.");
        }
    }

    private static void TestExtendedCanQueryAndSafeResponseGuards()
    {
        var view = BuildExtendedView(BaseFrame);
        var after51 = BuildExtendedView(BaseFrame + 1);

        // 1. property_breakdown ownership (own empire/city/army/squadron/unit vs foreign)
        foreach (ulong ownId in new[] { OwnEmpireGuid, OwnCityA, OwnArmyGuid, OwnSquadronGuid, OwnLandUnitGuid, OwnAirUnitGuid })
        {
            var r = BaseReq(EmpirePreviewChecks.PropertyBreakdownKind);
            r.EntityGuid = ownId; r.PropertyName = "FoodNet";
            Check(EmpirePreviewChecks.CanQuery(view, r), $"Own entity {ownId} must pass property_breakdown CanQuery.");
        }
        foreach (ulong foreignId in new[] { ForeignEmpireGuid, ForeignCity, ForeignArmyGuid, ForeignUnitGuid, 0UL })
        {
            var r = BaseReq(EmpirePreviewChecks.PropertyBreakdownKind);
            r.EntityGuid = foreignId; r.PropertyName = "FoodNet";
            Check(!EmpirePreviewChecks.CanQuery(view, r), $"Foreign/invalid entity {foreignId} must fail property_breakdown CanQuery.");
        }

        // 2. district_failures ownership + explored settlement-territory guard
        var dfOk = BaseReq(EmpirePreviewChecks.DistrictFailuresKind);
        dfOk.SettlementGuid = OwnCityA; dfOk.DefinitionName = "Extension_Base_Food"; dfOk.TileIndices = new List<int> { 10, 11 };
        Check(EmpirePreviewChecks.CanQuery(view, dfOk), "Own settlement + own explored tiles must pass district_failures CanQuery.");

        var dfForeignTerr = BaseReq(EmpirePreviewChecks.DistrictFailuresKind);
        dfForeignTerr.SettlementGuid = OwnCityA; dfForeignTerr.DefinitionName = "Extension_Base_Food"; dfForeignTerr.TileIndices = new List<int> { ForeignVisibleDepositTile };
        Check(!EmpirePreviewChecks.CanQuery(view, dfForeignTerr), "Tile outside settlement territories must fail district_failures CanQuery.");

        var dfUnexplored = BaseReq(EmpirePreviewChecks.DistrictFailuresKind);
        dfUnexplored.SettlementGuid = OwnCityA; dfUnexplored.DefinitionName = "Extension_Base_Food"; dfUnexplored.TileIndices = new List<int> { 999 };
        Check(!EmpirePreviewChecks.CanQuery(view, dfUnexplored), "Unexplored tile must fail district_failures CanQuery.");

        var dfResp = new NativeEmpireQueryResponse
        {
            Selection = dfOk, SandboxFrame = BaseFrame + 1, Succeeded = true, RequestStatus = "Completed",
            DistrictFailures = new DistrictPlacementFailuresPreviewDto
            {
                SettlementGuid = OwnCityA, DistrictName = "Extension_Base_Food",
                Tiles = new List<DistrictTileFailureDto>
                {
                    new() { TileIndex = 10, CanPlace = true, FailureFlags = "None" },
                    new() { TileIndex = 11, CanPlace = false, FailureFlags = "TerrainPrerequisiteWrong" }
                }
            }
        };
        Check(EmpirePreviewChecks.SafeResponse(view, after51, dfOk, dfResp), "Valid district_failures response must pass SafeResponse.");
        dfResp.DistrictFailures.Tiles[1].TileIndex = 12;
        Check(!EmpirePreviewChecks.SafeResponse(view, after51, dfOk, dfResp), "Mismatched tile index in district_failures must fail SafeResponse.");

        // 3. fortification_breakdown ownership / LiveVisible guard
        var fortOwn = BaseReq(EmpirePreviewChecks.FortificationBreakdownKind);
        fortOwn.SettlementGuid = OwnCityA; fortOwn.DistrictGuid = OwnDistrictGuid;
        Check(EmpirePreviewChecks.CanQuery(view, fortOwn), "Own city + own district must pass fortification_breakdown CanQuery.");

        var fortMixed = BaseReq(EmpirePreviewChecks.FortificationBreakdownKind);
        fortMixed.SettlementGuid = OwnCityA; fortMixed.DistrictGuid = ForeignVisibleDistrictGuid;
        Check(!EmpirePreviewChecks.CanQuery(view, fortMixed), "Own city paired with foreign district must fail fortification_breakdown CanQuery.");

        var fortVisForeign = BaseReq(EmpirePreviewChecks.FortificationBreakdownKind);
        fortVisForeign.SettlementGuid = ForeignCity; fortVisForeign.DistrictGuid = ForeignVisibleDistrictGuid;
        Check(view.Map.ExploredHexTiles.Any(h=>h.VisibilityState=="LiveVisible" &&
            h.VisibleDistrictGuid==ForeignVisibleDistrictGuid) && !EmpirePreviewChecks.CanQuery(view, fortVisForeign),
            "A visible foreign marker does not authorize city modifier or health reads.");

        var fortFogForeign = BaseReq(EmpirePreviewChecks.FortificationBreakdownKind);
        fortFogForeign.SettlementGuid = ForeignCity; fortFogForeign.DistrictGuid = ForeignFoggedDistrictGuid;
        Check(!EmpirePreviewChecks.CanQuery(view, fortFogForeign), "ExploredFogged foreign district must fail fortification_breakdown CanQuery.");

        // 4. deposit_extraction FoW + revealed + owned-or-LiveVisible guard
        var depOwn = BaseReq(EmpirePreviewChecks.DepositExtractionKind); depOwn.TileIndex = OwnDepositTile;
        Check(EmpirePreviewChecks.CanQuery(view, depOwn), "Own fogged revealed deposit must pass deposit_extraction CanQuery.");

        var depVis = BaseReq(EmpirePreviewChecks.DepositExtractionKind); depVis.TileIndex = ForeignVisibleDepositTile;
        Check(EmpirePreviewChecks.CanQuery(view, depVis), "LiveVisible foreign revealed deposit must pass deposit_extraction CanQuery.");

        var depFog = BaseReq(EmpirePreviewChecks.DepositExtractionKind); depFog.TileIndex = ForeignFoggedDepositTile;
        Check(!EmpirePreviewChecks.CanQuery(view, depFog), "ExploredFogged foreign deposit must fail deposit_extraction CanQuery.");

        var depEmpty = BaseReq(EmpirePreviewChecks.DepositExtractionKind); depEmpty.TileIndex = EmptyOwnTile;
        Check(!EmpirePreviewChecks.CanQuery(view, depEmpty), "Tile with no revealed deposit must fail deposit_extraction CanQuery.");

        // 5. trade_roads FoW + KnownMajor + IsStolen redaction guard
        var trOwn = BaseReq(EmpirePreviewChecks.TradeRoadsKind); trOwn.TerritoryIndex = ExploredTerritory;
        Check(EmpirePreviewChecks.CanQuery(view, trOwn), "Explored territory must pass trade_roads CanQuery.");

        var trUnexp = BaseReq(EmpirePreviewChecks.TradeRoadsKind); trUnexp.TerritoryIndex = UnexploredTerritory;
        Check(!EmpirePreviewChecks.CanQuery(view, trUnexp), "Unexplored territory must fail trade_roads CanQuery.");

        var trFogForeign = BaseReq(EmpirePreviewChecks.TradeRoadsKind); trFogForeign.TerritoryIndex = ForeignExploredTerritory;
        var trFogResp = new NativeEmpireQueryResponse
        {
            Selection = trFogForeign, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            TradeRoads = new TradeRoadsPreviewDto
            {
                TerritoryIndex = ForeignExploredTerritory, TradeNodeIndex = 4, NodeTileIndex = ForeignFoggedDepositTile,
                TradeRoadCountFlags = "HasExternalTradeRoad",
                SellingRoads = new List<TradeNodeRoadCountEntryDto>
                {
                    new() { EmpireIndex = KnownPeer, OverallResources = 2, NumberOfDifferentResources = 1, IsFrozen = false, IsStolen = null }
                }
            }
        };
        Check(!EmpirePreviewChecks.SafeResponse(view, view, trFogForeign, trFogResp), "Fogged foreign trade node must fail SafeResponse to close live trade & harbor-relocation leak.");

        trFogResp.TradeRoads.SellingRoads[0].IsStolen = true;
        Check(!EmpirePreviewChecks.SafeResponse(view, view, trFogForeign, trFogResp), "Unredacted IsStolen on fogged foreign node must fail SafeResponse.");

        trFogResp.TradeRoads.NodeTileIndex = ForeignVisibleDepositTile;
        Check(!EmpirePreviewChecks.SafeResponse(view, view, trFogForeign, trFogResp), "Unredacted IsStolen on LiveVisible foreign node must fail SafeResponse (stealth-agent radar oracle closed).");

        trFogResp.TradeRoads.SellingRoads[0].IsStolen = null;
        Check(EmpirePreviewChecks.SafeResponse(view, view, trFogForeign, trFogResp), "LiveVisible foreign trade node with redacted IsStolen must pass SafeResponse.");

        trFogResp.TradeRoads.BuyingRoads.Add(new TradeNodeRoadCountEntryDto { EmpireIndex = UnmetPeer, OverallResources = 1 });
        Check(!EmpirePreviewChecks.SafeResponse(view, view, trFogForeign, trFogResp), "Unmet empire in trade_roads must fail SafeResponse.");
        trFogResp.TradeRoads.BuyingRoads.Clear();

        // 6. minor_tendency & minor_treaty_effects FoW guards
        var mtReq = BaseReq(EmpirePreviewChecks.MinorTendencyKind); mtReq.MinorEmpireIndex = KnownMinor; mtReq.AxisName = "Order";
        Check(EmpirePreviewChecks.CanQuery(view, mtReq), "Known minor tendency must pass CanQuery.");
        var mtResp = new NativeEmpireQueryResponse
        {
            Selection = mtReq, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            MinorTendency = new MinorTendencyPreviewDto
            {
                MinorEmpireIndex = KnownMinor, AxisName = "Order", IsAxisActive = true,
                CurrentAxisValue = 0, TargetAxisValue = -1, LocalEmpireAxisValue = 2,
                KnownInfluencingEmpires = new List<int> { Seat, KnownPeer }
            }
        };
        Check(EmpirePreviewChecks.SafeResponse(view, view, mtReq, mtResp), "Known influencing empires must pass SafeResponse.");
        mtResp.MinorTendency.KnownInfluencingEmpires.Add(UnmetPeer);
        Check(!EmpirePreviewChecks.SafeResponse(view, view, mtReq, mtResp), "Unmet influencing empire must fail SafeResponse.");
        mtResp.MinorTendency.KnownInfluencingEmpires.RemoveAt(2);
        mtResp.MinorTendency.IsAxisActive=null;
        Check(!EmpirePreviewChecks.SafeResponse(view, view, mtReq, mtResp), "Unobserved axis included inferred values.");
        mtResp.MinorTendency=new(){MinorEmpireIndex=KnownMinor,AxisName="Order"};
        Check(EmpirePreviewChecks.SafeResponse(view, view, mtReq, mtResp), "Missing axis is a valid unknown.");

        // Multi-payload exclusivity between extended and base payloads
        mtResp.NationalProjectCost = new NationalProjectCostPreviewDto { DefinitionName = "Leak" };
        Check(!EmpirePreviewChecks.SafeResponse(view, view, mtReq, mtResp), "Mixed extended + base payload must fail SafeResponse.");
        mtResp.NationalProjectCost = null;

        var trtReq = BaseReq(EmpirePreviewChecks.MinorTreatyEffectsKind); trtReq.MinorEmpireIndex = KnownMinor; trtReq.MinorTreatyName = "TradingCharter";
        Check(EmpirePreviewChecks.CanQuery(view, trtReq), "Known minor + valid treaty must pass CanQuery.");
        var trtCount = BaseReq(EmpirePreviewChecks.MinorTreatyEffectsKind); trtCount.MinorEmpireIndex = KnownMinor; trtCount.MinorTreatyName = "Count";
        Check(!EmpirePreviewChecks.CanQuery(view, trtCount), "MinorTreaty.Count must fail CanQuery.");

        // 7 & 8. unit_properties (Mode A + Mode B) & unit_veterancy ownership
        var upA = BaseReq(EmpirePreviewChecks.UnitPropertiesKind); upA.UnitGuid = OwnAirUnitGuid;
        Check(EmpirePreviewChecks.CanQuery(view, upA), "Own air unit Mode A must pass CanQuery.");
        var upForeign = BaseReq(EmpirePreviewChecks.UnitPropertiesKind); upForeign.UnitGuid = ForeignUnitGuid;
        Check(!EmpirePreviewChecks.CanQuery(view, upForeign), "Foreign unit Mode A must fail CanQuery.");
        var upMixed = BaseReq(EmpirePreviewChecks.UnitPropertiesKind); upMixed.UnitGuid = OwnLandUnitGuid; upMixed.DefinitionName = "Unit_Era1_Warrior";
        Check(!EmpirePreviewChecks.CanQuery(view, upMixed), "Mixed Mode A+B unit_properties must fail CanQuery.");
        var upB = BaseReq(EmpirePreviewChecks.UnitPropertiesKind); upB.DefinitionName = "Unit_Era1_Warrior"; upB.SettlementGuid = OwnCityA; upB.ContextGuid = OwnCityA;
        Check(EmpirePreviewChecks.CanQuery(view, upB), "Own city context Mode B must pass CanQuery.");
        var upBForeign = BaseReq(EmpirePreviewChecks.UnitPropertiesKind); upBForeign.DefinitionName = "Unit_Era1_Warrior"; upBForeign.SettlementGuid = ForeignCity;
        Check(!EmpirePreviewChecks.CanQuery(view, upBForeign), "Foreign city context Mode B must fail CanQuery.");

        var vetOwn = BaseReq(EmpirePreviewChecks.UnitVeterancyKind); vetOwn.UnitGuid = OwnLandUnitGuid;
        Check(EmpirePreviewChecks.CanQuery(view, vetOwn), "Own unit veterancy must pass CanQuery.");
        var vetForeign = BaseReq(EmpirePreviewChecks.UnitVeterancyKind); vetForeign.UnitGuid = ForeignUnitGuid;
        Check(!EmpirePreviewChecks.CanQuery(view, vetForeign), "Foreign unit veterancy must fail CanQuery.");

        // 9. status_effects ownership
        var stOwn = BaseReq(EmpirePreviewChecks.StatusEffectsKind); stOwn.EntityGuid = OwnSquadronGuid;
        Check(EmpirePreviewChecks.CanQuery(view, stOwn), "Own squadron status_effects must pass CanQuery.");
        var stForeign = BaseReq(EmpirePreviewChecks.StatusEffectsKind); stForeign.EntityGuid = ForeignArmyGuid;
        Check(!EmpirePreviewChecks.CanQuery(view, stForeign), "Foreign army status_effects must fail CanQuery.");
    }

    private static void TestExtendedFormatAndLiveReadAsyncEndToEnd()
    {
        var view = BuildExtendedView(BaseFrame);

        ToolProcessOutcome RunLive(string tab, string selector, Func<NativeEmpireQueryRequest, NativeEmpireQueryResponse?> builder, string? page = null) =>
            LiveEmpirePreviewPanel.ReadAsync(
                view, Seat, Turn, tab, selector, page,
                (q, _, _) => Task.FromResult(builder(q)),
                CancellationToken.None).GetAwaiter().GetResult();

        // 1. property_breakdown (city + sub-property AND empire-bound economy prop)
        var pbCity = RunLive("cities", "101:prop:PublicOrder:PublicOrderNet", q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            PropertyBreakdown = new PropertyBreakdownPreviewDto
            {
                EntityGuid = OwnCityA, PropertyName = "PublicOrder", SubPropertyName = "PublicOrderNet",
                Lines = new() { new() { Line = "Garrison %MissingLocKey", GainExact = 5m, BaseValue = "Fixed" } }
            }
        });
        Check(pbCity.Succeeded &&
              pbCity.Feedback.Contains("`PublicOrder` / SubProperty=`PublicOrderNet`") &&
              pbCity.Feedback.Contains("Babylon (`cityId=101`)") &&
              pbCity.Feedback.Contains("`+5` | Base=`Fixed`") &&
              !pbCity.Feedback.Contains("%MissingLocKey"),
            $"property_breakdown (city) mismatch:\n{pbCity.Feedback}");

        var pbEmp = RunLive("economy", "prop:MoneyNet", q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            PropertyBreakdown = new PropertyBreakdownPreviewDto
            {
                EntityGuid = OwnEmpireGuid, PropertyName = "MoneyNet",
                Lines = new() { new() { Line = "Unit Upkeep", GainExact = -12.5m, BaseValue = "Upkeep" } }
            }
        });
        Check(pbEmp.Succeeded && pbEmp.Feedback.Contains("`MoneyNet`") && pbEmp.Feedback.Contains("`-12.5`"),
            $"property_breakdown (economy) mismatch:\n{pbEmp.Feedback}");

        // 2. district_failures
        var dfRes = RunLive("cities", "101:district_fail:Extension_Base_Food:10,11", q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            DistrictFailures = new DistrictPlacementFailuresPreviewDto
            {
                SettlementGuid = OwnCityA, DistrictName = "Extension_Base_Food",
                Tiles = new()
                {
                    new() { TileIndex = 10, Column = 10, Row = 0, CanPlace = true, FailureFlags = "None" },
                    new() { TileIndex = 11, Column = 11, Row = 0, CanPlace = false, FailureFlags = "WonderOutOfTerritory|TerrainPrerequisiteWrong" }
                }
            }
        });
        Check(dfRes.Succeeded &&
              dfRes.Feedback.Contains("CanPlace=`true`, FailureFlags=`None`") &&
              dfRes.Feedback.Contains("WonderOutOfTerritory|TerrainPrerequisiteWrong"),
            $"district_failures mismatch:\n{dfRes.Feedback}");

        // 3. fortification_breakdown
        var fortRes = RunLive("cities", "101:fortification:201", q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            FortificationBreakdown = new FortificationBreakdownPreviewDto
            {
                SettlementGuid = OwnCityA, DistrictGuid = OwnDistrictGuid,
                Parts = new()
                {
                    new()
                    {
                        BaseValue = "Fixed", SourceCategory = "District", SourceType = "District",
                        SourceName = "Palisades", PropertyName = "Fortification", LocalizedSourceName = "Palisades",
                        NumberOfSources = 1, GainExact = 4m
                    }
                }
            }
        });
        Check(fortRes.Succeeded && fortRes.Feedback.Contains("`districtId=201`") &&
              fortRes.Feedback.Contains("`+4` | Property=`Fortification`") && fortRes.Feedback.Contains("Source=Palisades"),
            $"fortification_breakdown mismatch:\n{fortRes.Feedback}");

        // 4. deposit_extraction
        var depRes = RunLive("economy", "deposit:11", q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            DepositExtraction = new DepositExtractionPreviewDto
            {
                TileIndex = OwnDepositTile, Column = 11, Row = 0, ResourceName = "Horses",
                Lines = new() { new() { Line = "Base Deposit", GainExact = 1m, BaseValue = "Base" } }
            }
        });
        Check(depRes.Succeeded && depRes.Feedback.Contains("`Horses`") && depRes.Feedback.Contains("`+1`"),
            $"deposit_extraction mismatch:\n{depRes.Feedback}");

        // 5. trade_roads (LiveVisible foreign node)
        var trRes = RunLive("economy", "trade_node:8", q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            TradeRoads = new TradeRoadsPreviewDto
            {
                TerritoryIndex = ForeignExploredTerritory, TradeNodeIndex = 4, NodeTileIndex = ForeignVisibleDepositTile,
                TradeRoadCountFlags = "HasExternalTradeRoad|HasExternalResources",
                SellingRoads = new()
                {
                    new() { EmpireIndex = KnownPeer, OverallResources = 3, NumberOfDifferentResources = 2, IsFrozen = false, IsStolen = null }
                }
            }
        });
        Check(trRes.Succeeded && trRes.Feedback.Contains("Assyria (`territory=8`)") &&
              trRes.Feedback.Contains("IsFrozen=`false`, IsStolen=`unknown`"),
            $"trade_roads mismatch:\n{trRes.Feedback}");

        // 6a. minor_tendency (preserves 0 and negative values!)
        var mtRes = RunLive("diplomacy", "minor:5:tendency:Order", q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            MinorTendency = new MinorTendencyPreviewDto
            {
                MinorEmpireIndex = KnownMinor, AxisName = "Order", IsAxisActive = true,
                CurrentAxisValue = 0, TargetAxisValue = -2, LocalEmpireAxisValue = 1,
                KnownInfluencingEmpires = new() { Seat, KnownPeer }
            }
        });
        Check(mtRes.Succeeded && mtRes.Feedback.Contains("Current=`0`, Target=`-2`, LocalEmpire=`1`") &&
              mtRes.Feedback.Contains("`E1 (YOU)`, `E2`"),
            $"minor_tendency mismatch:\n{mtRes.Feedback}");

        foreach (bool? active in new bool?[]{null,false,true})
        {
            var queried=RunLive("diplomacy","minor:5:tendency:Order",q=>new NativeEmpireQueryResponse
            {
                Selection=q,SandboxFrame=BaseFrame,Succeeded=true,RequestStatus="Completed",
                MinorTendency=new(){MinorEmpireIndex=KnownMinor,AxisName="Order",IsAxisActive=active,
                    KnownInfluencingEmpires=active==true ? new List<int>() : null}
            });
            Check(queried.Succeeded && (active==true ? queried.Feedback.Contains("None known") :
                queried.Feedback.Contains("KnownInfluencingEmpires**: unknown") && !queried.Feedback.Contains("KnownInfluencingEmpires (0)")) &&
                (active!=null || queried.Feedback.Contains("IsAxisActive**: `unknown`")), "Missing, inactive and observed empty axis must differ: "+queried.Feedback);
        }

        // 6b. minor_treaty_effects
        var trtRes = RunLive("minors", "minor:5:treaty:TradingCharter", q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            MinorTreatyEffects = new MinorTreatyEffectsPreviewDto
            {
                MinorEmpireIndex = KnownMinor, TreatyName = "TradingCharter",
                EffectLines = new() { "+10% Money on Trade Routes" }
            }
        });
        Check(trtRes.Succeeded && trtRes.Feedback.Contains("`TradingCharter`") &&
              trtRes.Feedback.Contains("+10% Money on Trade Routes"),
            $"minor_treaty_effects mismatch:\n{trtRes.Feedback}");

        var novel=RunLive("minors","minor:5:treaty:additionalTREATY",q=>
        {
            Check(q.MinorTreatyName=="AdditionalTreaty","Did not bind the native treaty name.");
            return new NativeEmpireQueryResponse
            {
                Selection=q,SandboxFrame=BaseFrame,Succeeded=true,RequestStatus="Completed",
                MinorTreatyEffects=new(){MinorEmpireIndex=KnownMinor,TreatyName=q.MinorTreatyName,EffectLines=new()}
            };
        });
        Check(novel.Succeeded && novel.Feedback.Contains("AdditionalTreaty"),"Hard-coded parser dropped a new native treaty.");
        foreach(string unavailable in new[]{"Count","NotATreaty"})
        {
            var denied=RunLive("minors","minor:5:treaty:"+unavailable,_=>throw new InvalidOperationException("Unobserved treaty queried."));
            Check(!denied.Succeeded && denied.ErrorCode=="EmpirePreviewOutOfScope","Unknown treaty bypassed the seat catalogue.");
        }
        // 7a. unit_properties (Mode A: own unit with 0, false, negative VisionRange, health regen breakdown)
        var upARes = RunLive("military", "unit_props:502", q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            UnitProperties = new UnitPropertiesPreviewDto
            {
                UnitGuid = OwnAirUnitGuid, DefinitionName = "Unit_Era5_Fighter",
                IsAir = true, IsNaval = false, IsVehicle = true,
                HealthRatioExact = 0.8m, HitPointsExact = 100m, RemainingHitPointsExact = 80m, MissingHitPointsExact = 20m,
                HitPointsNetExact = 0m, HealthRegenExact = 0.1m, HealthRegenAfterBattleExact = 0m,
                BaseStrengthExact = 55m, CombatStrengthExact = 60m, AntiAirCombatStrengthExact = 65m, AttackRangeExact = 8m,
                MovementRatioExact = 1m, LandSpeedExact = 0m, NavalSpeedExact = 0m, VisionRangeExact = -1m,
                AttritionDamageRatioExact = 0m, LostAtSeaDamageRatioExact = 0m, TrespassingDamageRatioExact = 0m, SpyHuntDamageRatioExact = 0m,
                StealthValueExact = 0m, StealthMaxExact = 0m, StealthRegenExact = 0m, StealthDetectionExact = 2m,
                UnitUpkeepExact = 18m, VeterancyExact = 2m, UnitsKilledExact = 3m,
                HealthRegenBreakdown = new() { new() { Line = "Friendly Airfield", GainExact = 10m, BaseValue = "Terrain" } }
            }
        });
        Check(upARes.Succeeded &&
              upARes.Feedback.Contains("IsAir**: `true`, **IsNaval**: `false`, **IsVehicle**: `true`") &&
              upARes.Feedback.Contains("VisionRange=`-1`") &&
              upARes.Feedback.Contains("Friendly Airfield"),
            $"unit_properties Mode A mismatch:\n{upARes.Feedback}");

        // 7b. unit_properties (Mode B: definition + city context with IsAir/IsNaval/IsVehicle = null -> unknown)
        var upBRes = RunLive("military", "unit_def:Unit_Era1_Warrior:101", q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            UnitProperties = new UnitPropertiesPreviewDto
            {
                DefinitionName = "Unit_Era1_Warrior", ContextGuid = OwnCityA,
                BaseStrengthExact = 19m, CombatStrengthExact = 21m, LandSpeedExact = 4m, UnitUpkeepExact = 2m
            }
        });
        Check(upBRes.Succeeded &&
              upBRes.Feedback.Contains("Babylon (`cityId=101`)") &&
              upBRes.Feedback.Contains("IsAir**: `unknown`") &&
              upBRes.Feedback.Contains("CombatStrength=`21`"),
            $"unit_properties Mode B mismatch:\n{upBRes.Feedback}");

        // 8. unit_veterancy
        var vetRes = RunLive("military", "veterancy:501", q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            UnitVeterancy = new UnitVeterancyPreviewDto
            {
                UnitGuid = OwnLandUnitGuid, CurrentVeterancyLevelExact = 1m, IsMaxLevel = false,
                LowerExperienceThresholdExact = 0m, UpperExperienceThresholdExact = 40m, CurrentExperienceExact = 15m,
                AlreadyAppliedEffects = new() { "+1 Combat Strength" },
                NextEffectsToUnlock = new() { "+2 Combat Strength" }
            }
        });
        Check(vetRes.Succeeded &&
              vetRes.Feedback.Contains("Current=`1` | **IsMaxLevel**: `false`") &&
              vetRes.Feedback.Contains("+1 Combat Strength") &&
              vetRes.Feedback.Contains("+2 Combat Strength"),
            $"unit_veterancy mismatch:\n{vetRes.Feedback}");

        // 9. status_effects
        var stRes = RunLive("empire", "status_fx:101", q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            StatusEffects = new StatusEffectsPreviewDto
            {
                EntityGuid = OwnCityA,
                Categories = new()
                {
                    new()
                    {
                        CategoryName = "StatusCategory_Narrative",
                        LocalizedEffects = new() { "+10 Stability for 5 Turns" },
                        CostModifierLines = new() { "-15% District Industry Cost" }
                    }
                }
            }
        });
        Check(stRes.Succeeded &&
              stRes.Feedback.Contains("Category `StatusCategory_Narrative`") &&
              stRes.Feedback.Contains("+10 Stability for 5 Turns") &&
              stRes.Feedback.Contains("-15% District Industry Cost"),
            $"status_effects mismatch:\n{stRes.Feedback}");

        // Negative paths: pre-query OutOfScope, DefinitionNotFound on minor_tendency AxisName, FoW leak rejection
        var blockedUnit = LiveEmpirePreviewPanel.ReadAsync(
            view, Seat, Turn, "military", "unit_props:599", null,
            (_, _, _) => throw new Exception("Foreign unit_props must never invoke bridge query."),
            CancellationToken.None).GetAwaiter().GetResult();
        Check(!blockedUnit.Succeeded && blockedUnit.ErrorCode == "EmpirePreviewOutOfScope",
            $"Expected EmpirePreviewOutOfScope for foreign unit, got {blockedUnit.ErrorCode}.");

        var axisNotFound = RunLive("diplomacy", "minor:5:tendency:NoSuchAxis", q => new NativeEmpireQueryResponse
        {
            Selection = q, Succeeded = false, RequestStatus = "DefinitionNotFound"
        });
        Check(!axisNotFound.Succeeded && axisNotFound.ErrorCode == "DefinitionNotFound" &&
              axisNotFound.Feedback.Contains("NoSuchAxis"),
            $"Expected DefinitionNotFound naming NoSuchAxis, got {axisNotFound.ErrorCode}: {axisNotFound.Feedback}");

        var leakedTrade = RunLive("economy", "trade_node:8", q => new NativeEmpireQueryResponse
        {
            Selection = q, SandboxFrame = BaseFrame, Succeeded = true, RequestStatus = "Completed",
            TradeRoads = new TradeRoadsPreviewDto
            {
                TerritoryIndex = ForeignExploredTerritory, TradeNodeIndex = 4, NodeTileIndex = ForeignFoggedDepositTile,
                SellingRoads = new() { new() { EmpireIndex = KnownPeer, OverallResources = 5, IsStolen = true } }
            }
        });
        Check(!leakedTrade.Succeeded && leakedTrade.ErrorCode == "EmpirePreviewUnavailable",
            $"Unredacted IsStolen leak must be rejected cleanly, got {leakedTrade.ErrorCode}.");
    }
}
