using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-19 Beta verification suite:
/// - DiplomacyPanel.Compact &amp; TradeNetworkPanel emit B12 (0% refund) and B1 (prefer per-resource trade_buy) warnings,
///   and TradeNetworkPanel notes numberOfTradePerResourceType[] is not authoritative for active trade counts.
/// - CurrentRulesPanel (view-only) &amp; CurrentRulesPanel.Sections (&lt;= 890L) explicitly name both pollution switches
///   (GameOption_PollutionEnabled != "False" AND EndGameCondition_Pollution.IsEnabled == true), and speed_endgame
///   qualifies B9 with "when Money != Influence".
/// - WondersAndDeedsPanels removes raw internal "MR-24" dev label while keeping 0 Influence unclaim refund,
///   ArtificialWonderTooLateToUnclaim=1024, and SpaceRace quirk B3.
/// - map_city previewItem="Extension_Base_Airfield" warns [occupied silo — would replace missile silo!] when replacing
///   an own-occupied missile silo hex, stays quiet for unoccupied/foreign/non-airfield cases, and fails closed if seat &lt; 0.
/// </summary>
public static class MR19TradePollutionPanelsAndUxTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR19-Beta-1: DiplomacyPanel.Compact emits B12 and B1 warnings when offers exist and omits when empty or overview", () =>
        {
            var view = BuildTradeView();
            string partnerPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", "1");
            Assert(partnerPanel.Contains("Reducing/cancelling licenses grants 0% refund (B12).", StringComparison.Ordinal) &&
                   partnerPanel.Contains("Category buy-all triggers engine payout bug B1 on >=2 resources or vassal sellers — prefer per-resource trade_buy.", StringComparison.Ordinal),
                $"Targeted diplomacy panel must emit B12 & B1 trade quirk warnings:\n{partnerPanel}");

            // Compact overview must not spam the per-partner quirk line.
            string overviewPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", null);
            Assert(!overviewPanel.Contains("*Trade Quirks*:", StringComparison.Ordinal),
                $"Compact diplomacy overview must not duplicate per-partner *Trade Quirks* lines:\n{overviewPanel}");

            // Empty offers => omit trade quirk line.
            view.Diplomacy.MajorRelations[0].ExternalTrade!.Offers.Clear();
            string emptyOffersPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", "1");
            Assert(!emptyOffersPanel.Contains("*Trade Quirks*:", StringComparison.Ordinal),
                $"Empty offers list must omit *Trade Quirks*:\n{emptyOffersPanel}");
        });

        run("MR19-Beta-2: TradeNetworkPanel emits B12, numberOfTradePerResourceType[] caveat, and B1 warning while trade:internal stays domestic-only", () =>
        {
            var view = BuildTradeView();
            string tradePanel = EnginePanelInspector.InspectPanel(view, "trade", "1");
            Assert(tradePanel.Contains("0% refund on license reduction", StringComparison.Ordinal) &&
                   tradePanel.Contains("B12", StringComparison.Ordinal) &&
                   tradePanel.Contains("numberOfTradePerResourceType[]", StringComparison.Ordinal) &&
                   tradePanel.Contains("not authoritative for active trade counts", StringComparison.Ordinal) &&
                   tradePanel.Contains("Check `delivering` for receipts. Supply alone cannot establish delivery.", StringComparison.Ordinal) &&
                   !tradePanel.Contains("actively-delivered (`Avail > 0`)", StringComparison.Ordinal) &&
                   !tradePanel.Contains("[Avail>0] type", StringComparison.Ordinal) &&
                   !tradePanel.Contains("0-delivered cancels save", StringComparison.Ordinal) &&
                   tradePanel.Contains("bug B1", StringComparison.Ordinal) &&
                   tradePanel.Contains("prefer per-resource trade_buy", StringComparison.Ordinal),
                $"TradeNetworkPanel must emit B12, numberOfTradePerResourceType[] caveat, and B1 warning:\n{tradePanel}");

            string tradeAll = EnginePanelInspector.InspectPanel(view, "trade", null);
            Assert(tradeAll.Contains("numberOfTradePerResourceType[]", StringComparison.Ordinal) &&
                   tradeAll.Contains("0% refund on license reduction", StringComparison.Ordinal),
                $"Untargeted trade panel must emit B12 & numberOfTradePerResourceType[] caveat:\n{tradeAll}");

            string internalPanel = EnginePanelInspector.InspectPanel(view, "trade", "internal");
            Assert(!internalPanel.Contains("numberOfTradePerResourceType[]", StringComparison.Ordinal) &&
                   !internalPanel.Contains("0% refund on license reduction", StringComparison.Ordinal),
                $"Domestic trade:internal panel must not emit external trade license warnings:\n{internalPanel}");
        });

        run("MR19-Beta-3: CurrentRulesPanel & CurrentRulesPanel.Sections (<= 890L) name both pollution switches and qualify B9", () =>
        {
            string repo = FindRepoRoot();
            string sectionsPath = Path.Combine(repo, "src", "HumankindArena.CliHost", "Panels", "CurrentRulesPanel.Sections.cs");
            int sectionsLines = File.ReadAllLines(sectionsPath).Length;
            Assert(sectionsLines <= 890, $"CurrentRulesPanel.Sections.cs must stay <= 890L, got {sectionsLines}L.");

            const string expectedDualSwitch =
                "GameOption_PollutionEnabled != \"False\" AND EndGameCondition_Pollution.IsEnabled == true";

            var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 200, frame: 700);
            view.Economy.PollutionEnabled = true;
            view.Economy.GlobalPollutionStockExact = 1000m;
            view.Economy.GlobalEndGamePollutionThresholdExact = 15000m;
            view.Meta.EndGame = new EndGameStatusDto
            {
                Conditions = new List<EndGameConditionDto>
                {
                    new() { TypeName = "Pollution", DefinitionName = "EndGameCondition_Pollution", IsEnabled = true }
                }
            };

            var rules = new MatchRulesSnapshotDto
            {
                GameId = "mr19-beta-test",
                LoadId = "mr19-load",
                ExtractedTurn = 200,
                SandboxFrame = 700,
                GameSpeed = new GameSpeedRulesDto
                {
                    DefinitionName = "GameSpeed_Fast",
                    MoneyInstantCostMultiplier = 0.5m,
                    InfluenceInstantCostMultiplier = 0.5m
                },
                EndGame = new EndGameRulesDto
                {
                    Conditions = new List<EndGameConditionRuleDto>
                    {
                        new() { TypeName = "Pollution", DefinitionName = "EndGameCondition_Pollution", IsEnabled = true }
                    }
                },
                PollutionAndClimate = new PollutionAndClimateRulesDto
                {
                    PollutionDefinitionName = "PollutionDefinition_Default",
                    IsPollutionDisabled = false,
                    WorldSizeFactorExact = 1.5m,
                    BaseEndGamePollutionThresholdExact = 10000m,
                    EffectiveEndGamePollutionThresholdExact = 15000m
                }
            };

            // Active pollution (both view-only and rules-backed).
            string viewActive = CurrentRulesPanel.Format(view, null, null, "pollution");
            string rulesActive = CurrentRulesPanel.Format(view, rules, null, "pollution");
            Assert(viewActive.Contains(expectedDualSwitch, StringComparison.Ordinal) &&
                   rulesActive.Contains(expectedDualSwitch, StringComparison.Ordinal),
                $"Active pollution rules panels must name both switches.\nView:\n{viewActive}\nRules:\n{rulesActive}");

            // Disabled EndGame trigger with active Atmosphere tiers.
            view.Meta.EndGame.Conditions[0].IsEnabled = false;
            rules.EndGame.Conditions[0].IsEnabled = false;
            view.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = 0,
                ClimateAndTimeline = new ClimateAndTimelineDto
                {
                    IsPollutionDisabled = false,
                    WorldAtmospherePollutionStockExact = 1000m,
                    EndGamePollutionThresholdExact = 15000m,
                    AtmospherePollutionTiers = new List<AtmospherePollutionTierDto>
                    {
                        new() { Level = 0, LevelName = "Low", ThresholdExact = 5000m }
                    }
                }
            };
            string viewEndOff = CurrentRulesPanel.Format(view, null, null, "pollution");
            string rulesEndOff = CurrentRulesPanel.Format(view, rules, null, "pollution");
            Assert(viewEndOff.Contains(expectedDualSwitch, StringComparison.Ordinal) &&
                   rulesEndOff.Contains(expectedDualSwitch, StringComparison.Ordinal),
                $"EndGame-disabled pollution panels must name both switches.\nView:\n{viewEndOff}\nRules:\n{rulesEndOff}");

            // Fully disabled pollution.
            view.Economy.PollutionEnabled = false;
            view.LateSocietyEconomy.ClimateAndTimeline.IsPollutionDisabled = true;
            rules.PollutionAndClimate.IsPollutionDisabled = true;
            string viewFullOff = CurrentRulesPanel.Format(view, null, null, "pollution");
            string rulesFullOff = CurrentRulesPanel.Format(view, rules, null, "pollution");
            Assert(viewFullOff.Contains(expectedDualSwitch, StringComparison.Ordinal) &&
                   rulesFullOff.Contains(expectedDualSwitch, StringComparison.Ordinal),
                $"Fully disabled pollution panels must name both switches.\nView:\n{viewFullOff}\nRules:\n{rulesFullOff}");

            // B9 qualification in speed_endgame.
            string speedPanel = CurrentRulesPanel.Format(view, rules, null, "speed_endgame");
            string? moneyLine = speedPanel.Split('\n').Select(l => l.TrimEnd('\r'))
                .FirstOrDefault(l => l.StartsWith("- MoneyInstantCostMultiplier:", StringComparison.Ordinal));
            Assert(moneyLine != null &&
                   moneyLine.Contains("when Money != Influence", StringComparison.Ordinal) &&
                   moneyLine.Contains("quirk B9", StringComparison.Ordinal),
                $"speed_endgame MoneyInstantCostMultiplier line must qualify B9 with 'when Money != Influence':\n{speedPanel}");
        });

        run("MR19-Beta-4: WondersAndDeedsPanels removes raw MR-24 label while keeping 0 Influence, 1024, and SpaceRace B3", () =>
        {
            var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 210, frame: 800);
            view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_AngkorWat",
                LocalizedName = "Angkor Wat",
                EraIndex = 3,
                Status = "Unclaimed",
                ClaimCheckKnown = true,
                CanClaimNow = true
            });
            string panel = EnginePanelInspector.InspectPanel(view, "wonders", null);
            Assert(!panel.Contains("MR-24", StringComparison.Ordinal) &&
                   panel.Contains("(see EndGame rules; engine ignores disabled toggle)", StringComparison.Ordinal) &&
                   panel.Contains("Unclaim refunds 0 Influence; cannot unclaim once InConstruction (ArtificialWonderTooLateToUnclaim=1024).", StringComparison.Ordinal) &&
                   panel.Contains("quirk B3", StringComparison.Ordinal) &&
                   panel.Contains("EndGameCondition_SpaceRace", StringComparison.Ordinal),
                $"Wonders panel must drop raw MR-24 label and keep player-facing unclaim/B3 notes:\n{panel}");
        });

        run("MR19-Beta-5: map_city previewItem=Extension_Base_Airfield warns on own-occupied missile silo only and enforces seat isolation", () =>
        {
            const string expectedWarn = "[occupied silo — would replace missile silo!]";
            int siloTile = 3 * 20 + 4;
            int freeSiloTile = 3 * 20 + 5;

            var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 260, frame: 900);
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 1, OwnerEmpireIndex = 0, SettlementGuid = 901UL
            });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = siloTile, Column = 4, Row = 3, TerritoryIndex = 1,
                TerrainType = "TerrainType_Grassland", VisibilityState = "LiveVisible"
            });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = freeSiloTile, Column = 5, Row = 3, TerritoryIndex = 1,
                TerrainType = "TerrainType_Grassland", VisibilityState = "LiveVisible"
            });
            view.Military.MissileSiloTileIndices.Add(siloTile);
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 50001UL, OwnerEmpireIndex = 0, Column = 4, Row = 3, TileIndex = siloTile,
                UnitCount = 1, OwnSquadronType = "Missile",
                LeaderUnitDefinitionName = "AirUnit_Era6_Common_CruiseMissile"
            });

            var city = new SettlementCompleteState
            {
                SettlementGuid = 901UL, Name = "Babylon", Status = "City",
                Column = 3, Row = 3, TileIndex = 3 * 20 + 3, MainTerritoryIndex = 1,
                Districts = new List<DistrictCompleteState>
                {
                    new()
                    {
                        DistrictGuid = 1101UL, DefinitionName = "Extension_Base_MissileSilo",
                        LocalizedName = "Missile Silo", DistrictType = "Extension",
                        TileIndex = siloTile, Column = 4, Row = 3, Status = "Normal",
                        Yields = new FimsDto()
                    },
                    new()
                    {
                        DistrictGuid = 1102UL, DefinitionName = "Extension_Base_MissileSilo",
                        LocalizedName = "Missile Silo", DistrictType = "Extension",
                        TileIndex = freeSiloTile, Column = 5, Row = 3, Status = "Normal",
                        Yields = new FimsDto()
                    }
                },
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = "Extension_Base_Airfield", LocalizedName = "Aerodrome",
                        Category = "Extension", ProductionCost = 200f, IsAvailable = true,
                        ValidPlacementTileOrder = "EngineFimsSorted",
                        ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                        {
                            new() { TileIndex = siloTile, Column = 4, Row = 3, TerritoryIndex = 1 },
                            new() { TileIndex = freeSiloTile, Column = 5, Row = 3, TerritoryIndex = 1 }
                        }
                    }
                }
            };
            view.Settlements.Add(city);

            string preview = LiveMapDatabase.ExecuteMapCity(view, "901", previewItem: "Extension_Base_Airfield", compact: true);
            string[] lines = preview.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
            string? occLine = lines.FirstOrDefault(l => l.Contains("`(4,3)`", StringComparison.Ordinal));
            string? freeLine = lines.FirstOrDefault(l => l.Contains("`(5,3)`", StringComparison.Ordinal));
            Assert(occLine != null && occLine.Contains("ReplacesBuilt:", StringComparison.Ordinal) &&
                   occLine.Contains(expectedWarn, StringComparison.Ordinal),
                $"Occupied missile silo replacement line must warn:\n{preview}");
            Assert(freeLine != null && freeLine.Contains("ReplacesBuilt:", StringComparison.Ordinal) &&
                   !freeLine.Contains("occupied silo", StringComparison.Ordinal),
                $"Unoccupied missile silo replacement line must not warn:\n{preview}");

            // Strict seat isolation: foreign squadron on tile must NOT trigger warning.
            view.Military.OwnSquadrons[0].OwnerEmpireIndex = 1;
            string foreignWarn = LiveMapDatabase.FormatAirfieldOccupiedSiloWarning(
                view, "Extension_Base_Airfield", city.Districts[0]);
            Assert(foreignWarn.Length == 0,
                $"Foreign squadron must never trigger occupied silo warning, got: '{foreignWarn}'.");

            // Fail-closed on invalid viewer seat and non-airfield district.
            view.Military.OwnSquadrons[0].OwnerEmpireIndex = 0;
            Assert(LiveMapDatabase.FormatAirfieldOccupiedSiloWarning(
                view, "Extension_Base_Industry", city.Districts[0]).Length == 0,
                "Non-airfield previewItem must not emit occupied silo warning.");
            view.Meta.EmpireIndex = -1;
            Assert(LiveMapDatabase.FormatAirfieldOccupiedSiloWarning(
                view, "Extension_Base_Airfield", city.Districts[0]).Length == 0,
                "Unknown viewer seat (-1) must fail closed for occupied silo warning.");
        });
    }

    private static EmpireCompleteHumanView BuildTradeView()
    {
        var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 180, frame: 600);
        view.Economy.Resources.Add(new EmpireResourceStateDto
        {
            Name = "Luxury11", MapResourceName = "Resource11", LocalizedName = "Salt",
            IsStrategic = false, IsDiscovered = true, HasAppeared = true,
            TotalAccessCount = 2, TotalAccessCountExact = 2m
        });
        view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
        {
            OtherEmpireIndex = 1, OtherIsAlive = true, DiplomaticState = "Peace",
            ExternalTrade = new TradePartnerStateDto
            {
                RoadStatus = "Active", TradeFailureFlags = "None",
                IsLuxuryTradeAllowed = true, IsStrategicTradeAllowed = true,
                LuxuryCatalogVisible = true, StrategicCatalogVisible = true,
                Offers = new List<TradedResourceOfferDto>
                {
                    new()
                    {
                        ResourceName = "Luxury11", ResourceType = "Resource11", LocalizedName = "Salt",
                        IsStrategic = false, AvailableCount = 3, PurchasedCount = 1, AffordableCount = 1,
                        MoneyCostExact = 100m, IncreaseTradeFailures = "None", DecreaseTradeFailures = "None"
                    }
                }
            }
        });
        return view;
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat, int width, int height, int turn, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat, GameId = "mr19-beta-test", LoadId = "mr19-load",
            BridgeVersion = "0.6.20", Turn = turn, SandboxFrame = frame,
            WorldWidth = width, WorldHeight = height, NumberOfMajorEmpires = 4, IsAlive = true,
            KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = seat, IsSelf = true },
                new() { EmpireIndex = (seat + 1) % 4 }
            }
        },
        Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = width * height },
        Economy = new EconomyAndResourcesState(),
        EraAndCulture = new EraAndCultureState(),
        Religion = new ReligionCompleteState(),
        Technology = new TechnologyCompleteState(),
        CultureAndCivics = new CultureAndCivicsState(),
        WondersAndProjects = new WondersAndProjectsState(),
        Diplomacy = new DiplomacyCompleteState(),
        Military = new MilitaryCompleteState(),
        Settlements = new List<SettlementCompleteState>(),
        UnavailableSections = new List<string>()
    };

    private static string FindRepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "HumankindLLMArena.sln"))) return dir;
            string? parent = Path.GetDirectoryName(dir);
            if (parent == dir) break;
            dir = parent!;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from BaseDirectory.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR19-Beta assertion failed: " + message);
    }
}
