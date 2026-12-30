using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-17 Beta verification suite:
/// - MR16 P1-3 live B9 wiring: MergeCityOptionDto.UsesMoneySpeedMultiplierOnInfluence fires MergeCityB9Warning
///   even with matchRules == null; explicit false suppresses; null falls back to rules (fail-closed when both null).
/// - Deficit escalation warnings (Money -> GameEffect_MajorEmpire_Bankrupt, Influence -> IllegitimacyDescriptorName)
///   strictly at Stock &lt; 0 &amp;&amp; Consecutive == 0 (seat-isolated on EmpireLiveRulesDto) + pop-buyout Ceiling note.
/// - FieldOperationsPanel omits blocked DLC6 agent_action footer when ExpansionActive == false and distinguishes
///   Agents=0/0 vs unused AgentCap.
/// - AirProduction/MilitaryNativeBreakdownPanel occupied silo vs Airfield BuildableSites note, Reinforcements=
///   overlap phrasing clarity, and CurrentRulesPanel.Sections.cs &lt;= 890L with consistent 'disconnected Bridge'.
/// </summary>
public static class MR17EconomyPanelsB9LiveAndUxTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR17-Beta-1: Live B9 warning fires from UsesMoneySpeedMultiplierOnInfluence with matchRules == null and wires matchRules on cities/actions", () =>
        {
            const string expectedB9 = ExpansionQuote.MergeCityB9Warning;
            var divergingRules = MakeSpeedRules(0.7m, 1.0m);

            var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 120, frame: 400);
            var city = new SettlementCompleteState
            {
                SettlementGuid = 1001UL,
                Name = "Memphis",
                Status = "City",
                MainTerritoryIndex = 1,
                AbsorbableCities = new List<MergeCityOptionDto>
                {
                    new()
                    {
                        TargetCityGuid = 1002UL,
                        TargetCityName = "Thebes",
                        CanMergeNow = true,
                        CostExact = 450m,
                        FailureFlags = "None",
                        UsesMoneySpeedMultiplierOnInfluence = true
                    }
                },
                SettlementActionSummaries = new List<SettlementActionSummaryDto>
                {
                    new()
                    {
                        OperationName = "merge_city",
                        ActionName = "MergeCityIntoCity",
                        AvailabilityKnown = true,
                        CanDoNow = true,
                        IsAvailable = true,
                        CurrencyType = "Influence",
                        InfluenceCostExact = 450m
                    }
                }
            };
            view.Settlements.Add(city);

            // Live flag == true fires even with matchRules == null across cities, cities:actions, and ExpansionQuote.Merge.
            string citiesLive = EnginePanelInspector.InspectPanel(view, "cities", null);
            string actionsLive = EnginePanelInspector.InspectPanel(view, "cities", "1001:actions");
            string mergeDirect = ExpansionQuote.Merge(city);
            Assert(citiesLive.Contains(expectedB9, StringComparison.Ordinal) &&
                   actionsLive.Contains(expectedB9, StringComparison.Ordinal) &&
                   mergeDirect.Contains(expectedB9, StringComparison.Ordinal),
                $"UsesMoneySpeedMultiplierOnInfluence=true must emit MergeCityB9Warning even when matchRules == null.\nCities:\n{citiesLive}\nActions:\n{actionsLive}");

            // Explicit false suppresses warning even when divergingRules are passed.
            city.AbsorbableCities[0].UsesMoneySpeedMultiplierOnInfluence = false;
            string citiesFalse = EnginePanelInspector.InspectPanel(view, "cities", null, null, null, divergingRules);
            string actionsFalse = EnginePanelInspector.InspectPanel(view, "cities", "1001:actions", null, null, divergingRules);
            Assert(!citiesFalse.Contains("quirk B9", StringComparison.Ordinal) &&
                   !actionsFalse.Contains("quirk B9", StringComparison.Ordinal),
                "Explicit UsesMoneySpeedMultiplierOnInfluence=false must suppress MergeCityB9Warning.");

            // Null flag + null rules fails closed (no warning).
            city.AbsorbableCities[0].UsesMoneySpeedMultiplierOnInfluence = null;
            string citiesNullBoth = EnginePanelInspector.InspectPanel(view, "cities", null);
            string actionsNullBoth = EnginePanelInspector.InspectPanel(view, "cities", "1001:actions");
            Assert(!citiesNullBoth.Contains("quirk B9", StringComparison.Ordinal) &&
                   !actionsNullBoth.Contains("quirk B9", StringComparison.Ordinal),
                "Null UsesMoneySpeedMultiplierOnInfluence with null matchRules must fail closed.");

            // Null flag + diverging rules via InspectPanel 7-param overload fires on both cities and cities:actions.
            string citiesRules = EnginePanelInspector.InspectPanel(view, "cities", null, null, null, divergingRules);
            string actionsRules = EnginePanelInspector.InspectPanel(view, "cities", "1001:actions", null, null, divergingRules);
            Assert(citiesRules.Contains(expectedB9, StringComparison.Ordinal) &&
                   actionsRules.Contains(expectedB9, StringComparison.Ordinal),
                "InspectPanel with MatchRulesSnapshotDto must wire B9 warning to both cities and cities:actions.");
        });

        run("MR17-Beta-2: Deficit escalation warnings fire strictly at Stock < 0 && Consecutive == 0 with seat isolation", () =>
        {
            var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 120, frame: 400);
            view.Economy.MoneyStock = -10f;
            view.Economy.MoneyStockExact = -10m;
            view.Economy.MoneyNet = -5f;
            view.Economy.MoneyNetExact = -5m;
            view.Economy.ConsecutiveTurnsInMoneyDeficit = 0;
            view.Economy.InfluenceStock = -4f;
            view.Economy.InfluenceStockExact = -4m;
            view.Economy.InfluenceNet = -2f;
            view.Economy.InfluenceNetExact = -2m;

            string explainLive = TreasuryReading.Explain(view);
            Assert(explainLive.Contains("GameEffect_MajorEmpire_Bankrupt", StringComparison.Ordinal) &&
                   explainLive.Contains("resets to 0 iff Stock >= 0", StringComparison.Ordinal) &&
                   !explainLive.Contains("BANKRUPT", StringComparison.Ordinal),
                $"Money Stock < 0 with Consecutive == 0 must emit Bankrupt turn-end escalation warning without uppercase BANKRUPT:\n{explainLive}");

            // Legacy pre-0.6.19 path also emits escalation warning.
            view.Meta.BridgeVersion = "0.6.18";
            string explainLegacy = TreasuryReading.Explain(view);
            Assert(explainLegacy.Contains("GameEffect_MajorEmpire_Bankrupt", StringComparison.Ordinal) &&
                   explainLegacy.Contains("resets to 0 iff Stock >= 0", StringComparison.Ordinal),
                $"Legacy TreasuryReading.Explain must emit Bankrupt escalation warning at Stock < 0 && Consecutive == 0:\n{explainLegacy}");
            view.Meta.BridgeVersion = "0.6.20";

            // Non-zero stock or non-zero streak or null streak omits warning.
            view.Economy.MoneyStock = 0f;
            view.Economy.MoneyStockExact = 0m;
            Assert(!TreasuryReading.Explain(view).Contains("GameEffect_MajorEmpire_Bankrupt", StringComparison.Ordinal),
                "Stock >= 0 must omit Money escalation warning.");
            view.Economy.MoneyStock = -10f;
            view.Economy.MoneyStockExact = -10m;
            view.Economy.ConsecutiveTurnsInMoneyDeficit = 1;
            Assert(!TreasuryReading.Explain(view).Contains("GameEffect_MajorEmpire_Bankrupt", StringComparison.Ordinal),
                "Consecutive > 0 must omit Stock<0&&Consecutive==0 Money escalation warning.");
            view.Economy.ConsecutiveTurnsInMoneyDeficit = null;
            Assert(!TreasuryReading.Explain(view).Contains("GameEffect_MajorEmpire_Bankrupt", StringComparison.Ordinal),
                "Null consecutive count must fail closed and omit escalation warning.");

            // LiveRules path emits both Money & Influence escalation warnings when seat matches, and blocks foreign seat.
            var ownLiveRules = new EmpireLiveRulesDto
            {
                GameId = view.Meta.GameId,
                LoadId = view.Meta.LoadId,
                Turn = view.Meta.Turn,
                SandboxFrame = view.Meta.SandboxFrame,
                EmpireIndex = 0,
                EvaluatedMultipliers = new Dictionary<string, decimal?>
                {
                    ["ConsecutiveTurnEndedInMoneyDeficit"] = 0m,
                    ["ConsecutiveTurnEndedInInfluenceDeficit"] = 0m
                }
            };
            string econOwn = EnginePanelInspector.InspectPanel(view, "economy", null, null, null, null, ownLiveRules);
            Assert(econOwn.Contains("GameEffect_MajorEmpire_Bankrupt", StringComparison.Ordinal) &&
                   econOwn.Contains("IllegitimacyDescriptorName", StringComparison.Ordinal),
                $"Economy panel with matching liveRules must emit both Money & Influence escalation warnings:\n{econOwn}");

            string liveRulesPanel = CurrentRulesPanel.Format(view, null, ownLiveRules, "live");
            Assert(liveRulesPanel.Contains("GameEffect_MajorEmpire_Bankrupt", StringComparison.Ordinal) &&
                   liveRulesPanel.Contains("IllegitimacyDescriptorName", StringComparison.Ordinal),
                $"rules:live must emit both Money & Influence escalation warnings:\n{liveRulesPanel}");

            // Foreign seat liveRules must never leak.
            var foreignLiveRules = new EmpireLiveRulesDto
            {
                GameId = view.Meta.GameId,
                LoadId = view.Meta.LoadId,
                Turn = view.Meta.Turn,
                SandboxFrame = view.Meta.SandboxFrame,
                EmpireIndex = 2,
                EvaluatedMultipliers = new Dictionary<string, decimal?>
                {
                    ["ConsecutiveTurnEndedInMoneyDeficit"] = 0m,
                    ["ConsecutiveTurnEndedInInfluenceDeficit"] = 0m
                }
            };
            string econForeign = EnginePanelInspector.InspectPanel(view, "economy", null, null, null, null, foreignLiveRules);
            Assert(!econForeign.Contains("GameEffect_MajorEmpire_Bankrupt", StringComparison.Ordinal) &&
                   !econForeign.Contains("IllegitimacyDescriptorName", StringComparison.Ordinal),
                "Foreign EmpireLiveRulesDto must never trigger viewer deficit escalation warnings.");
        });

        run("MR17-Beta-3: Pop-buyout readout states Ceiling((cost-invested)/rate) and min 1 pop when rawPop < 1", () =>
        {
            var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 120, frame: 400);
            var q = new QueuedConstructionDto
            {
                QueueIndex = 0,
                DefinitionName = "Infrastructure_Granary",
                BuyoutPopulationCost = 1f,
                BuyoutPopulationExact = 1m,
                Presentation = new QueuePresentationDto
                {
                    PopulationButtonVisible = true,
                    PopulationAllowed = true,
                    PopulationAffordable = true,
                    PopulationBuyoutIndustry = 120f,
                    ProductionCostExact = 100m,
                    ProductionInvestedExact = 80m,
                    ProductionGainExact = 20m,
                    Started = true
                }
            };
            var city = new SettlementCompleteState
            {
                SettlementGuid = 2001UL,
                Name = "Assur",
                Status = "City",
                Population = 5f,
                ConstructionQueue = new List<QueuedConstructionDto> { q }
            };
            view.Settlements.Add(city);

            string buyoutPanel = BuyoutLedger.Render(view, new List<SettlementCompleteState> { city });
            string nativeProgress = BuyoutLedger.NativeProgress(q);
            Assert(buyoutPanel.Contains("Ceiling((cost-invested)/rate)", StringComparison.Ordinal) &&
                   buyoutPanel.Contains("minimum 1 pop when rawPop < 1", StringComparison.Ordinal),
                $"BuyoutLedger.Render must include Ceiling pop-buyout note:\n{buyoutPanel}");
            Assert(nativeProgress.Contains("Pop buyout provides 120 Ind", StringComparison.Ordinal) &&
                   nativeProgress.Contains("Ceiling((cost-invested)/rate)", StringComparison.Ordinal) &&
                   nativeProgress.Contains("min 1 pop when rawPop < 1", StringComparison.Ordinal),
                $"BuyoutLedger.NativeProgress must include Ceiling pop-buyout note:\n{nativeProgress}");
        });

        run("MR17-Beta-4: FieldOperationsPanel omits blocked DLC6 agent_action footer when ExpansionActive == false and distinguishes Agents=0/0 vs unused AgentCap", () =>
        {
            var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 150, frame: 500);
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 9001UL,
                OwnerEmpireIndex = 0,
                Column = 5,
                Row = 2,
                TileIndex = 45,
                StealthValue = 10f,
                StealthMax = 10f,
                IsIntelGatherer = true,
                Units = new List<UnitCompleteState>
                {
                    new()
                    {
                        UnitGuid = 9002UL,
                        DefinitionName = "Unit_Era6_Common_Agent",
                        LocalizedName = "Agent",
                        AttackRange = 1f
                    }
                }
            });
            view.Diplomacy.ExpansionActive = false;
            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0,
                OwnAgentCap = new AgentCapSummaryDto { AgentCountingTowardHardCap = 0m, AgentHardCap = 0m }
            };

            string opsZeroCap = EnginePanelInspector.InspectPanel(view, "military", "operations");
            Assert(!opsZeroCap.Contains("Use agent_action with armyId", StringComparison.Ordinal) &&
                   opsZeroCap.Contains("bombard:artillery_strike", StringComparison.Ordinal) &&
                   opsZeroCap.Contains("Agents=0/0 (0 cap slots)", StringComparison.Ordinal) &&
                   opsZeroCap.Contains("DLC6 is inactive", StringComparison.Ordinal),
                $"ExpansionActive=false with 0/0 cap must suppress agent_action footer and distinguish Agents=0/0:\n{opsZeroCap}");

            view.LateWarTelemetry.OwnAgentCap = new AgentCapSummaryDto { AgentCountingTowardHardCap = 0m, AgentHardCap = 4m };
            string opsUnusedCap = EnginePanelInspector.InspectPanel(view, "military", "operations");
            Assert(opsUnusedCap.Contains("AgentCap=0/4 is unused", StringComparison.Ordinal) &&
                   !opsUnusedCap.Contains("Agents=0/0", StringComparison.Ordinal),
                $"ExpansionActive=false with 0/4 cap must retain 'AgentCap=0/4 is unused':\n{opsUnusedCap}");

            view.Diplomacy.ExpansionActive = true;
            string opsActive = EnginePanelInspector.InspectPanel(view, "military", "operations");
            Assert(opsActive.Contains("Use agent_action with armyId", StringComparison.Ordinal),
                $"ExpansionActive=true must keep agent_action usage footer:\n{opsActive}");
        });

        run("MR17-Beta-5: Occupied silo vs Airfield BuildableSites note, Reinforcements= overlap clarity, and CurrentRulesPanel.Sections.cs <= 890L with 'disconnected Bridge'", () =>
        {
            // 1. AirProduction marks occupied missile silo and clarifies != empty Airfield build site.
            var view = BuildBaseView(seat: 0, width: 100, height: 40, turn: 356, frame: 1200);
            int siloTile = 9 * 100 + 69;
            view.Military.MissileSiloTileIndices.Add(siloTile);
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 42350UL, OwnerEmpireIndex = 0, Column = 69, Row = 9, TileIndex = siloTile,
                SquadronState = "Idle", LeaderUnitDefinitionName = "AirUnit_Era6_Common_CruiseMissile",
                UnitCount = 1, OwnRosterVerified = true, OwnSquadronType = "Missile",
                OwnAirfieldDistrictGuid = 7202UL, OwnAirfieldStatus = "Normal",
                Units = new List<UnitCompleteState> { new() { UnitGuid = 42351UL, DefinitionName = "AirUnit_Era6_Common_CruiseMissile" } }
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 801UL, Name = "Carthage", Status = "City",
                Districts = new List<DistrictCompleteState>
                {
                    new() { DistrictGuid = 7202UL, DefinitionName = "Extension_Base_MissileSilo", TileIndex = siloTile, Status = "Normal" }
                },
                UnitSpawnSlots = new List<UnitSpawnSlotDto>
                {
                    new() { UnitSpawnType = "Missile", HasSpawnPoint = true, TileIndex = siloTile }
                },
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = "Extension_Base_Airfield", Category = "Air", IsPositionable = true,
                        IsAvailable = true, ProductionCost = 600f, ValidPlacementTilesTotalCount = 3,
                        ValidPlacementTiles = new List<DistrictPlacementOptionDto> { new() { TileIndex = 10 * 100 + 68, Column = 68, Row = 10 } }
                    }
                }
            });
            string airPanel = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(airPanel.Contains("occupied MissileSilo", StringComparison.Ordinal) &&
                   airPanel.Contains("(69,9) [occupied]", StringComparison.Ordinal),
                $"AirProduction must mark occupied missile silo (69,9) and distinguish from Airfield BuildableSites:\n{airPanel}");

            // 2. Reinforcements= clarifies overlapping OwnVisible/OwnJoinUnknown/ThirdPartyRole subsets.
            var battle = new BattleCompleteState
            {
                BattleGuid = 777UL, BattleState = BattleActionPolicy.StateConfirmation,
                AttackerEmpireIndex = 1, DefenderEmpireIndex = 2, IsFinished = false,
                Reinforcements = new List<BattleReinforcementDto>
                {
                    new()
                    {
                        ArmyGuid = 11UL, EmpireIndex = 0, IsVisibleToViewer = true,
                        OwnCandidate = true, CanJoin = false, CanJoinHere = null, IsThirdParty = true
                    },
                    new()
                    {
                        ArmyGuid = 12UL, EmpireIndex = 0, IsVisibleToViewer = true,
                        OwnCandidate = true, CanJoin = false, CanJoinHere = null, IsThirdParty = true
                    }
                }
            };
            string summary = V065FollowupRenderFacts.FormatBattleReportPromptSuffix(battle, viewerEmpireIndex: 0);
            Assert(summary.Contains("OwnVisible=2", StringComparison.Ordinal) &&
                   summary.Contains("CanJoin=0", StringComparison.Ordinal) &&
                   summary.Contains("OwnJoinUnknown=2", StringComparison.Ordinal) &&
                   summary.Contains("ThirdPartyRole=2", StringComparison.Ordinal) &&
                   summary.Contains("subsets overlap OwnVisible", StringComparison.Ordinal),
                $"Reinforcements summary must clarify overlapping subsets:\n{summary}");

            // 3. CurrentRulesPanel.Sections.cs <= 890L and consistent 'disconnected Bridge' wording across rules:speed & rules:diplomacy.
            string repo = FindRepoRoot();
            string secPath = Path.Combine(repo, "src", "HumankindArena.CliHost", "Panels", "CurrentRulesPanel.Sections.cs");
            int secLines = File.ReadAllLines(secPath).Length;
            Assert(secLines <= 890, $"CurrentRulesPanel.Sections.cs must stay <= 890L, got {secLines}L.");

            string speedOffline = CurrentRulesPanel.Format(view, null, null, "speed_endgame");
            string dipOffline = CurrentRulesPanel.Format(view, null, null, "diplomacy_war");
            Assert(speedOffline.Contains("disconnected Bridge", StringComparison.Ordinal) &&
                   dipOffline.Contains("disconnected Bridge", StringComparison.Ordinal) &&
                   !dipOffline.Contains("older bridge", StringComparison.OrdinalIgnoreCase),
                $"Offline rules:speed_endgame and rules:diplomacy_war must use consistent 'disconnected Bridge' wording.\nDip:\n{dipOffline}");
        });
    }

    private static MatchRulesSnapshotDto MakeSpeedRules(decimal? moneyMult, decimal? influenceMult) => new()
    {
        GameId = "mr17-beta-test",
        LoadId = "mr17-load",
        ExtractedTurn = 120,
        SandboxFrame = 400,
        GameSpeed = new GameSpeedRulesDto
        {
            DefinitionName = "GameSpeed_Endless",
            MoneyInstantCostMultiplier = moneyMult,
            InfluenceInstantCostMultiplier = influenceMult
        }
    };

    private static EmpireCompleteHumanView BuildBaseView(int seat, int width, int height, int turn, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat, GameId = "mr17-beta-test", LoadId = "mr17-load",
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
        if (!condition) throw new InvalidOperationException(message);
    }
}
