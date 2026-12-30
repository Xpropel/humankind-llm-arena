using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 28 Track 2 (CliHost Stability Hierarchy, Air/Battle UX, Prompt Compaction &amp; Manuals Sync)
/// deterministic offline verification suite:
/// - C-P0-1: Native-order hierarchical StabilityTooltipBreakdown ([Bulletpoint] nesting, CapClamp/FloorClamp blank-label fixes,
///           fail-closed District itemization, current vs target stability clarity);
/// - C-P0-2: MapCityLens.cs:236 LegacyMercuryDb gating on live 0.6.20;
/// - C-P0-3: All CliHost .cs files strictly &lt;= 970 lines (incl. Minor.cs, V065FollowupRenderFacts.cs &amp; Helpers.cs &lt;= 250);
/// - C-P1-1: Tactical [bu=&lt;id&gt;] tagging, viewer-owned read-only TryRenderOwnBattleUnitInspection (fail-closed on foreign), manual 06 sync;
/// - C-P1-2: Air in-this-city wording, Patrolling/Partial CAP across air/military/[L2.9], CAP overlap breakdown, CurrentRulesPanel live Atmosphere,
///           Wonders native status counts, Built Extensions + subset fortification, Expansionist peak note, and P2 polish;
/// - C-P1-3: Late-game Era 5-6 [L2.9] default-flag compaction + header detail hoist and [L2.4] compact Settlement HUD Legend.
/// </summary>
public static class Round28CliHostStabilityAirAndPrompt20Tests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "manuals")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static EmpireCompleteHumanView BuildLive0620View(int seat = 0, int turn = 356, int era = 6) =>
        new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20", GameId = "r28_live_test", LoadId = "r28_load_1",
                EmpireIndex = seat, EmpireName = "Phoenicians", Turn = turn, SandboxFrame = 9800,
                WorldWidth = 76, WorldHeight = 43, WorldWrap = true, NumberOfMajorEmpires = 4,
                IsAlive = true, OwnFame = 8400f, OwnFameExact = 8400m, OwnFameRank = 0,
                FameLeaderboardEnabled = true, GameSpeedMultiplier = 1f,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Phoenicians", CurrentFactionName = "Civilization_Era6_Americans", Fame = 8400f, FameExact = 8400m, EraIndex = era, Rank = 0, IsSelf = seat == 0, IsAlive = true },
                    new() { EmpireIndex = 1, EmpireName = "Swedes", CurrentFactionName = "Civilization_Era6_Swedes", Fame = 7900f, FameExact = 7900m, EraIndex = era, Rank = 1, IsSelf = seat == 1, IsAlive = true }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = era, CurrentEraName = $"Era{era}",
                CurrentFactionName = "Civilization_Era6_Americans",
                CurrentFactionLocalizedName = "Americans",
                AffinityOrientation = "Expansionist",
                EraStarsEarned = 14, EraStarsRequired = era >= 6 ? 0 : 7, IsNextEraUnlocked = false,
                HistoricalFactionNames = new List<string> { "Civilization_Era0_Tribe", "Civilization_Era6_Americans" }
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 15000f, MoneyStockExact = 15000m, MoneyNet = 450f, MoneyNetExact = 450m,
                InfluenceStock = 25000f, InfluenceStockExact = 25000m, InfluenceNet = 220f, InfluenceNetExact = 220m,
                ResearchNet = 620f, ResearchNetExact = 620m, FaithTotal = 140f, FaithTotalExact = 140m,
                Stability = 74f, PublicOrderCrisisThreshold = 30f, PublicOrderEcstaticThreshold = 90f,
                CityCap = 6, CityCountingTowardCap = 2
            },
            CultureAndCivics = new CultureAndCivicsState { CivicEffectsPopulatedByBridge = true, AxesUnlocked = true },
            Diplomacy = new DiplomacyCompleteState { GrievanceViewerEmpireIndex = seat, ExpansionActive = true },
            EventsAndNotifications = new EventsAndNotificationsState { NarrativeListComplete = true },
            Map = new MapVisionState { HexTilesIncluded = true, ExploredTileCount = 400, VisibleTileCount = 180 }
        };

    public static void Register(Action<string, Action> run)
    {
        run("R28-C-P0-1a: StabilityBreakdownFormatter nests [Bulletpoint] children in native order, computes exact Sidon +10% sum, and attaches fail-closed itemized Districts", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 93, era: 2);
            var sidon = new SettlementCompleteState
            {
                SettlementGuid = 801UL, Name = "Sidon", Status = "City", IsCapital = true,
                Column = 10, Row = 10, TileIndex = 10 * 76 + 10, MainTerritoryIndex = 1,
                AttachedTerritoryIndices = new List<int> { 1, 2 },
                StabilityCurrent = 51f, StabilityTarget = 10f,
                CurrentPublicOrderState = "Contentment", TargetPublicOrderState = "Unrest",
                IsInCrisis = false,
                LiveMeasures = new SettlementLiveMeasuresDto { IsInCrisis = false, PublicOrderMinimum = 0f, PublicOrderMaximum = 100f },
                StabilityTooltipBreakdown = new List<PropertyBreakdownLineDto>
                {
                    new() { Label = "Base", Gain = 40f, GainExact = 40m, BaseValue = "Standard", BaseValueCode = 0 },
                    new() { Label = "from Infrastructure", Gain = 35f, GainExact = 35m, BaseValue = "Standard", BaseValueCode = 0 },
                    new() { Label = "[Bulletpoint] <c=FFFFFF>Aqueduct</c>", Gain = 20f, GainExact = 20m, BaseValue = "None", BaseValueCode = 0 },
                    new() { Label = "[Bulletpoint] Public Fountain", Gain = 15f, GainExact = 15m, BaseValue = "None", BaseValueCode = 0 },
                    new() { Label = "from Stonehenge", Gain = 5f, GainExact = 5m, BaseValue = "Standard", BaseValueCode = 0 },
                    new() { Label = "from Ideology", Gain = 20f, GainExact = 20m, BaseValue = "Standard", BaseValueCode = 0 },
                    new() { Label = "from Capital", Gain = 50f, GainExact = 50m, BaseValue = "Standard", BaseValueCode = 0 },
                    new() { Label = "from Stationed Units", Gain = 10f, GainExact = 10m, BaseValue = "Standard", BaseValueCode = 0 },
                    new() { Label = "from District", Gain = -130f, GainExact = -130m, BaseValue = "Standard", BaseValueCode = 0 },
                    new() { Label = "from attached Territories", Gain = -20f, GainExact = -20m, BaseValue = "Standard", BaseValueCode = 0 }
                },
                StabilityBreakdown = new List<PropertyBreakdownLineDto>
                {
                    new() { Label = "Farmers Quarter [Extension_Base_Food]", DescriptorName = "Extension_Base_Food", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Farmers Quarter [Extension_Base_Food]", DescriptorName = "Extension_Base_Food", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Farmers Quarter [Extension_Base_Food]", DescriptorName = "Extension_Base_Food", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Makers Quarter [Extension_Base_Industry]", DescriptorName = "Extension_Base_Industry", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Makers Quarter [Extension_Base_Industry]", DescriptorName = "Extension_Base_Industry", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Makers Quarter [Extension_Base_Industry]", DescriptorName = "Extension_Base_Industry", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Research Quarter [Extension_Base_Science]", DescriptorName = "Extension_Base_Science", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Research Quarter [Extension_Base_Science]", DescriptorName = "Extension_Base_Science", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Research Quarter [Extension_Base_Science]", DescriptorName = "Extension_Base_Science", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Research Quarter [Extension_Base_Science]", DescriptorName = "Extension_Base_Science", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Market Quarter [Extension_Base_Money]", DescriptorName = "Extension_Base_Money", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Market Quarter [Extension_Base_Money]", DescriptorName = "Extension_Base_Money", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Market Quarter [Extension_Base_Money]", DescriptorName = "Extension_Base_Money", SourceType = "District", Gain = -10f, GainExact = -10m },
                    // Wonder already broken out in STB as "+5 from Stonehenge" — must be excluded from District aggregate!
                    new() { Label = "Stonehenge [Extension_ArtificialWonder_Era1_Stonehenge]", DescriptorName = "Extension_ArtificialWonder_Era1_Stonehenge", SourceType = "District", Gain = 5f, GainExact = 5m }
                }
            };
            view.Settlements.Add(sidon);

            var (hdr, lines) = EnginePanelInspector.FormatStabilityBreakdownWithUncapped(sidon);
            Assert(hdr == "Uncapped=`10%`", $"Sidon exact uncapped header must equal 10% (no bullet double-count), got: {hdr}");
            Assert(lines.Contains("+35 Infrastructure [incl.: Aqueduct +20, Public Fountain +15]", StringComparison.Ordinal),
                $"Bulletpoint children must nest under preceding Infrastructure parent:\n{lines}");
            Assert(lines.Contains("-130 District [Districts: 4x Research Quarter -40, 3x Farmers Quarter -30, 3x Makers Quarter -30, 3x Market Quarter -30]", StringComparison.Ordinal) &&
                   !lines.Contains("Stonehenge +5]", StringComparison.Ordinal),
                $"District aggregate must attach fail-closed itemized summary excluding STB-broken-out Stonehenge:\n{lines}");

            // Native engine order must be preserved (not alphabetical)
            int idxBase = lines.IndexOf("+40 Base", StringComparison.Ordinal);
            int idxInfra = lines.IndexOf("+35 Infrastructure", StringComparison.Ordinal);
            int idxStone = lines.IndexOf("+5 Stonehenge", StringComparison.Ordinal);
            int idxDist = lines.IndexOf("-130 District", StringComparison.Ordinal);
            int idxTerr = lines.IndexOf("-20 attached Territories", StringComparison.Ordinal);
            Assert(idxBase >= 0 && idxBase < idxInfra && idxInfra < idxStone && idxStone < idxDist && idxDist < idxTerr,
                $"STB native order was violated:\n{lines}");

            // Fail-closed mismatch: perturb District sum by -5m -> [Districts: ...] MUST be omitted
            sidon.StabilityBreakdown.Add(new PropertyBreakdownLineDto
            {
                Label = "Garrison [Extension_Base_Military]", DescriptorName = "Extension_Base_Military", SourceType = "District", Gain = -5f, GainExact = -5m
            });
            var (_, mismatchLines) = EnginePanelInspector.FormatStabilityBreakdownWithUncapped(sidon);
            Assert(!mismatchLines.Contains("[Districts:", StringComparison.Ordinal) &&
                   mismatchLines.Contains("-130 District", StringComparison.Ordinal),
                $"Mismatched District sum must omit [Districts: ...] fail-closed:\n{mismatchLines}");

            // Current vs target stability clarity in Cities panel
            string cityPanel = EnginePanelInspector.InspectPanel(view, "cities", "801");
            Assert(cityPanel.Contains("Stability=51% -> target 10% (now -> target: `Contentment` -> `Unrest`, UI crisis=False)", StringComparison.Ordinal),
                $"Cities panel must clearly separate current vs target stability and UI crisis flag:\n{cityPanel}");
        });

        run("R28-C-P0-1b: StabilityBreakdownFormatter labels blank-label CapClamp (BaseValueCode=2/Surplus) and FloorClamp (BaseValueCode=3/Deficit)", () =>
        {
            var cappedCity = new SettlementCompleteState
            {
                SettlementGuid = 802UL, Name = "Utopia", Status = "City", StabilityTarget = 100f,
                LiveMeasures = new SettlementLiveMeasuresDto { PublicOrderMinimum = 0f, PublicOrderMaximum = 100f },
                StabilityTooltipBreakdown = new List<PropertyBreakdownLineDto>
                {
                    new() { Label = "Base", GainExact = 40m, BaseValue = "Standard", BaseValueCode = 0 },
                    new() { Label = "from Luxuries", GainExact = 898m, BaseValue = "Standard", BaseValueCode = 0 },
                    new() { Label = "", GainExact = -838m, BaseValue = "Surplus", BaseValueCode = 2 }
                }
            };
            var (capHdr, capLines) = EnginePanelInspector.FormatStabilityBreakdownWithUncapped(cappedCity);
            Assert(capHdr.Contains("Uncapped=`938%`", StringComparison.Ordinal) &&
                   capHdr.Contains("+838%", StringComparison.Ordinal) &&
                   capLines.Contains("Uncapped=+938% | CapClamp (100% cap) -838 -> Clamped=100%", StringComparison.Ordinal),
                $"Blank-label Surplus clamp must render CapClamp (100% cap) separated after uncapped sum:\nHDR={capHdr}\nLINES={capLines}");

            var flooredCity = new SettlementCompleteState
            {
                SettlementGuid = 803UL, Name = "Revolt", Status = "City", StabilityTarget = 0f,
                LiveMeasures = new SettlementLiveMeasuresDto { PublicOrderMinimum = 0f, PublicOrderMaximum = 100f },
                StabilityTooltipBreakdown = new List<PropertyBreakdownLineDto>
                {
                    new() { Label = "Base", GainExact = 40m, BaseValue = "Standard", BaseValueCode = 0 },
                    new() { Label = "from District", GainExact = -80.4m, BaseValue = "Standard", BaseValueCode = 0 },
                    new() { Label = "   ", GainExact = 40.4m, BaseValue = "Deficit", BaseValueCode = 3 }
                }
            };
            var (floorHdr, floorLines) = EnginePanelInspector.FormatStabilityBreakdownWithUncapped(flooredCity);
            Assert(floorHdr.Contains("Uncapped=`-40.4%`", StringComparison.Ordinal) &&
                   floorHdr.Contains("floored at 0%", StringComparison.Ordinal) &&
                   floorLines.Contains("Uncapped=-40.4% | FloorClamp (0% floor) +40.4 -> Clamped=0%", StringComparison.Ordinal),
                $"Blank-label Deficit clamp must render FloorClamp (0% floor) separated after uncapped sum:\nHDR={floorHdr}\nLINES={floorLines}");

            // Direct FormatNativeLine safety on blank clamp rows
            string nativeCap = EnginePanelInspector.FormatNativeLine(new PropertyBreakdownLineDto { Label = "", GainExact = -838m, BaseValue = "Surplus", BaseValueCode = 2 });
            string nativeFloor = EnginePanelInspector.FormatNativeLine(new PropertyBreakdownLineDto { Label = "", GainExact = 40.4m, BaseValue = "Deficit", BaseValueCode = 3 });
            Assert(nativeCap.Contains("CapClamp (100% cap): `-838`", StringComparison.Ordinal) &&
                   nativeFloor.Contains("FloorClamp (0% floor): `+40.4`", StringComparison.Ordinal),
                $"FormatNativeLine must never emit empty label on clamp rows: cap='{nativeCap}', floor='{nativeFloor}'");
        });

        run("R28-C-P0-2: MapCityLens.cs:236 gates LegacyMercuryDb on live Bridge >= 0.6.20 when previewing a Wonder", () =>
        {
            OfficialEnglishLocalization.ResetLegacyMercuryDbForTest();
            long beforeLegacy = OfficialEnglishLocalization.LegacyMercuryDbAccessCount;

            var view = BuildLive0620View(seat: 0, turn: 120, era: 2);
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 901UL, Name = "Sidon", Status = "City", IsCapital = true,
                Column = 10, Row = 10, TileIndex = 10 * 76 + 10, MainTerritoryIndex = 1,
                AttachedTerritoryIndices = new List<int> { 1 }
            });
            view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era1_Stonehenge", LocalizedName = "Stonehenge",
                EraIndex = 1, Status = "Unclaimed", ClaimedByEmpireIndex = -1, CanClaimNow = true,
                ClaimCheckKnown = true, EffectLines = new List<string>()
            });
            view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era1_PyramidsOfGiza", LocalizedName = "Pyramids of Giza",
                EraIndex = 1, Status = "Built", IsBuilt = true, ClaimedByEmpireIndex = 1,
                EffectLines = new List<string> { "+20 Stability on City" }
            });

            string mapCity = LiveMapDatabase.ExecuteMapCity(view, "901", previewItem: "Extension_ArtificialWonder_Era1_Stonehenge", compact: true);
            Assert(mapCity.Contains("Stonehenge", StringComparison.Ordinal), $"Expected Stonehenge preview card:\n{mapCity}");
            Assert(!OfficialEnglishLocalization.IsLegacyMercuryDbLoaded &&
                   OfficialEnglishLocalization.LegacyMercuryDbAccessCount == beforeLegacy,
                "MapCityLens wonder preview on live 0.6.20 must NEVER load or access LegacyMercuryDb.");
        });

        run("R28-C-P1-1: Battle units render [bu=<id>], viewer-owned TryRenderOwnBattleUnitInspection works read-only & rejects foreign fail-closed, manual 06 synced", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 140, era: 3);
            var battle = new BattleCompleteState
            {
                BattleGuid = 95001UL, BattleType = "Field", BattleState = "ContenderRound",
                CurrentRound = 1, MaximumRoundCount = 3, BattleTileIndex = 22 * 76 + 14, BattleColumn = 14, BattleRow = 22,
                AttackerEmpireIndex = 0, DefenderEmpireIndex = 1,
                BattleUnits = new List<BattleUnitDto>
                {
                    new()
                    {
                        EmpireIndex = 0, OwnBattleUnitGuid = 5191UL, DefinitionName = "LandUnit_Era2_Common_Horsemen",
                        LocalizedName = "Horsemen", State = "Idle", TileIndex = 22 * 76 + 14, Column = 14, Row = 22,
                        IsVisibleToViewer = true, CombatHealthRatio = 0.85f, OwnActionDoneInBattleFlags = "HasMoved"
                    },
                    new()
                    {
                        EmpireIndex = 1, OwnBattleUnitGuid = 9999UL, DefinitionName = "LandUnit_Era1_Common_Warrior",
                        LocalizedName = "Warriors", State = "Idle", TileIndex = 22 * 76 + 15, Column = 15, Row = 22,
                        IsVisibleToViewer = true, CombatHealthRatio = 1f
                    }
                },
                Report = new BattleReportDto
                {
                    Available = true, RoundCount = 1,
                    Units = new List<BattleReportUnitDto>
                    {
                        new()
                        {
                            EmpireIndex = 0, BattleUnitGuid = 5191UL, UnitGuid = 601UL, ArmyGuid = 501UL,
                            DefinitionName = "LandUnit_Era2_Common_Horsemen", LocalizedName = "Horsemen",
                            UnitClassName = "HeavyCavalry", BattleUnitState = "Idle",
                            TileIndex = 22 * 76 + 14, Column = 14, Row = 22, CombatStrengthExact = 31m,
                            HealthRatio = 0.85f, IsVisibleToViewer = true,
                            ViewerTurn = new BattleViewerUnitTurnDto
                            {
                                MovementRatio = 0.5f, IsTurnFinished = false, IsDeployedAndIdle = true,
                                OwnRoundActions = new EngineFlags { MaskHex = "0x0", Names = Array.Empty<string>() }
                            }
                        },
                        new()
                        {
                            EmpireIndex = 1, BattleUnitGuid = 9999UL, DefinitionName = "LandUnit_Era1_Common_Warrior",
                            LocalizedName = "Warriors", BattleUnitState = "Idle", IsVisibleToViewer = true
                        }
                    }
                }
            };
            view.Military.ActiveBattles.Add(battle);

            string visTag = EnginePanelInspector.FormatVisibleBattleUnitsTag(battle, view);
            Assert(visTag.Contains("E0:Horsemen[bu=5191]:Idle@(14,22)(HP=85%)", StringComparison.Ordinal) &&
                   visTag.Contains("E1:Warriors:Idle@(15,22)(HP=100%)", StringComparison.Ordinal) &&
                   !visTag.Contains("#5191", StringComparison.Ordinal) &&
                   !visTag.Contains("9999", StringComparison.Ordinal),
                $"VisibleUnits must tag own tactical units with [bu=<id>] and never leak enemy GUIDs:\n{visTag}");

            string? ownCard = EnginePanelInspector.TryRenderOwnBattleUnitInspection(view, 5191UL);
            string viaPanel = EnginePanelInspector.InspectPanel(view, "military", "unit:5191");
            Assert(ownCard != null &&
                   ownCard.Contains("Tactical Battle Unit [bu=5191] (Read-Only) | battleId=95001", StringComparison.Ordinal) &&
                   ownCard.Contains("targetId=\"battle:95001\"", StringComparison.Ordinal) &&
                   ownCard.Contains("OwnRoundActions=none (0x0)", StringComparison.Ordinal) &&
                   ownCard.Contains("strategic unitId=601", StringComparison.Ordinal) &&
                   viaPanel == ownCard,
                $"Viewer-owned tactical battle unit fallback card failed:\n{viaPanel}");

            // Fail-closed: foreign battle unit 9999 and unknown 7777 must return null / error
            Assert(EnginePanelInspector.TryRenderOwnBattleUnitInspection(view, 9999UL) == null &&
                   EnginePanelInspector.TryRenderOwnBattleUnitInspection(view, 7777UL) == null &&
                   EnginePanelInspector.InspectPanel(view, "military", "unit:9999").Contains("No matching own unit", StringComparison.Ordinal),
                "Foreign or unknown tactical battle unit ID must be rejected fail-closed.");

            string manual06 = File.ReadAllText(Path.Combine(FindRepoRoot(), "manuals", "06_action_tools_and_protocol_reference.md"));
            Assert(manual06.Contains("unit:<strategicUnitId>", StringComparison.Ordinal) &&
                   manual06.Contains("[bu=<battleUnitId>]", StringComparison.Ordinal),
                "manuals/06_action_tools_and_protocol_reference.md must document strategic unit:<strategicUnitId> vs tactical [bu=<battleUnitId>].");
        });

        run("R28-C-P1-2a: Air in-this-city wording, Patrolling/Partial CAP across air/military/[L2.9], and CAP overlap breakdown", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 356, era: 6);
            int airTile1 = 10 * 76 + 10;
            int airTile2 = 12 * 76 + 15;
            view.Military.AirportTileIndices.Add(airTile1);
            view.Military.AirportTileIndices.Add(airTile2);
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 43601UL, OwnerEmpireIndex = 0, Column = 10, Row = 10, TileIndex = airTile1,
                SquadronState = "Idle", UnitCount = 4, OwnRosterVerified = true, IsLockedByBattle = false, IsLockedByAirStrike = false,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 101UL, DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", LocalizedName = "Multirole Fighter", HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = true },
                    new() { UnitGuid = 102UL, DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", LocalizedName = "Multirole Fighter", HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = true },
                    new() { UnitGuid = 103UL, DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", LocalizedName = "Multirole Fighter", HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = false },
                    new() { UnitGuid = 104UL, DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", LocalizedName = "Multirole Fighter", HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = false }
                }
            });
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 43602UL, OwnerEmpireIndex = 0, Column = 15, Row = 12, TileIndex = airTile2,
                SquadronState = "Idle", UnitCount = 2, OwnRosterVerified = true, IsLockedByBattle = false, IsLockedByAirStrike = false,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 201UL, DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", LocalizedName = "Multirole Fighter", HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = true },
                    new() { UnitGuid = 202UL, DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", LocalizedName = "Multirole Fighter", HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = true }
                }
            });
            // Multi-city with 1 empire airfield in City1 so Cities 2-4 exercise "0 built airfields in this city"
            var noAirView = BuildLive0620View(seat: 0, turn: 356, era: 6);
            int city1AirTile = 5 * 76 + 5;
            noAirView.Military.AirportTileIndices.Add(city1AirTile);
            for (int c = 1; c <= 4; c++)
            {
                var cityObj = new SettlementCompleteState
                {
                    SettlementGuid = (ulong)(900 + c), Name = $"City{c}", Status = "City", MainTerritoryIndex = c,
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new() { DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", Category = "Air", IsPositionable = false, IsAvailable = c == 1, FailureFlags = c == 1 ? "None" : "NoAirSpawnPointAvailable", ProductionCostExact = 900m },
                        new() { DefinitionName = "Extension_Base_MissileSilo", Category = "Missile", IsPositionable = true, IsAvailable = true, ValidPlacementTilesTotalCount = 0, ValidPlacementTilesTruncated = false, ProductionCostExact = 1100m }
                    }
                };
                if (c == 1)
                    cityObj.Districts.Add(new DistrictCompleteState { DistrictGuid = 9901UL, DefinitionName = "Extension_Base_Airfield", DistrictType = "Extension", TileIndex = city1AirTile, Column = 5, Row = 5 });
                noAirView.Settlements.Add(cityObj);
            }

            string airNoFields = EnginePanelInspector.InspectPanel(noAirView, "military", "air");
            Assert(airNoFields.Contains("0 built airfields in this city", StringComparison.Ordinal) &&
                   airNoFields.Contains("Unlocked facilities — 0 valid placement tiles for new/additional build in this city (checked per city)", StringComparison.Ordinal),
                $"AirProduction must clarify '0 built airfields in this city' and '(checked per city)':\n{airNoFields}");

            string airPanel = EnginePanelInspector.InspectPanel(view, "military", "air");
            string milPanel = EnginePanelInspector.InspectPanel(view, "military", null);
            string prompt = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"))).PromptMarkdown;
            Assert(airPanel.Contains("Partial CAP (2/4 patrolling, 2 idle)", StringComparison.Ordinal) &&
                   airPanel.Contains("Patrolling (2/2)", StringComparison.Ordinal) &&
                   milPanel.Contains("State=`Partial CAP (2/4 patrolling, 2 idle)`", StringComparison.Ordinal) &&
                   milPanel.Contains("State=`Patrolling (2/2)`", StringComparison.Ordinal) &&
                   prompt.Contains("State=`Partial CAP (2/4 patrolling, 2 idle)`", StringComparison.Ordinal) &&
                   prompt.Contains("State=`Patrolling (2/2)`", StringComparison.Ordinal) &&
                   !prompt.Contains("State=`Idle`", StringComparison.Ordinal),
                $"Squadrons with active patrols must render Partial CAP / Patrolling in air, military, and [L2.9]:\nPROMPT:\n{prompt}");

            // Overlapping CAP coverage across 2 squadrons (Sq 43601 covers 1..4, Sq 43602 covers 3..6 => 6 unique, 8 slots, 2 overlapped: Terr#[3, 4])
            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 356, SandboxFrame = 9800,
                TerritoryAirPatrols = new List<TerritoryAirPatrolDto>
                {
                    new() { TerritoryIndex = 1, PatrollingUnitCount = 2, OwnPatrollingUnitGuids = new() { 101UL, 102UL }, ForeignPatrollingUnitCount = 0 },
                    new() { TerritoryIndex = 2, PatrollingUnitCount = 2, OwnPatrollingUnitGuids = new() { 101UL, 102UL }, ForeignPatrollingUnitCount = 0 },
                    new() { TerritoryIndex = 3, PatrollingUnitCount = 4, OwnPatrollingUnitGuids = new() { 101UL, 102UL, 201UL, 202UL }, ForeignPatrollingUnitCount = 0 },
                    new() { TerritoryIndex = 4, PatrollingUnitCount = 4, OwnPatrollingUnitGuids = new() { 101UL, 102UL, 201UL, 202UL }, ForeignPatrollingUnitCount = 0 },
                    new() { TerritoryIndex = 5, PatrollingUnitCount = 2, OwnPatrollingUnitGuids = new() { 201UL, 202UL }, ForeignPatrollingUnitCount = 0 },
                    new() { TerritoryIndex = 6, PatrollingUnitCount = 2, OwnPatrollingUnitGuids = new() { 201UL, 202UL }, ForeignPatrollingUnitCount = 0 }
                }
            };
            var patrolSb = new System.Text.StringBuilder();
            LateWarTelemetryPanels.AppendAirPatrolsAndInfrastructure(patrolSb, view.LateWarTelemetry, view);
            string patrolsPanel = patrolSb.ToString();
            Assert(patrolsPanel.Contains("6 unique patrolled territories (8 squadron CAP slots; 2 overlapped: Terr#[3, 4]", StringComparison.Ordinal),
                $"Overlapping CAP territories must report unique territories, total CAP slots, and overlapped list:\n{patrolsPanel}");
        });

        run("R28-C-P1-2b: CurrentRulesPanel live Atmosphere, Wonders status breakdown, Built Extensions & subset fortification, Expansionist peak note", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 356, era: 6);
            view.Meta.EndGame = new EndGameStatusDto
            {
                Conditions = new List<EndGameConditionDto>
                {
                    new() { TypeName = "EmpireEliminated", IsEnabled = true },
                    new() { TypeName = "Pollution", IsEnabled = false }
                }
            };
            view.Economy.PollutionEnabled = false;
            view.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 356, SandboxFrame = 9800,
                ClimateAndTimeline = new ClimateAndTimelineDto
                {
                    IsPollutionDisabled = false, HasWorldPollutionStarted = true,
                    AtmospherePollutionLevel = 1, AtmospherePollutionLevelName = "High Pollution",
                    AtmospherePollutionStatusName = "Climate_L1",
                    WorldAtmospherePollutionStockExact = 18500m
                }
            };
            string rulesSummary = CurrentRulesPanel.Format(view, null, null, "summary");
            Assert(rulesSummary.Contains("Atmosphere=L1 High Pollution (Status=Climate_L1, Global=18500; detail: view_panel(tab=\"rules\", targetId=\"pollution\"))", StringComparison.Ordinal),
                $"CurrentRulesPanel must inline live Atmosphere pollution tier:\n{rulesSummary}");

            // Wonders native breakdown
            view.WondersAndProjects.ClaimAnyWonderFailures = "AllArtificialWondersAlreadyClaimed";
            view.WondersAndProjects.ClaimableWondersTotalCount = 0;
            view.WondersAndProjects.ArtificialWonders = new List<ArtificialWonderDto>
            {
                new() { DefinitionName = "Extension_ArtificialWonder_Era1_A", LocalizedName = "W1", EraIndex = 1, Status = "Built", IsBuilt = true, ClaimedByEmpireIndex = 0 },
                new() { DefinitionName = "Extension_ArtificialWonder_Era2_B", LocalizedName = "W2", EraIndex = 2, Status = "Built", IsBuilt = true, ClaimedByEmpireIndex = 1 },
                new() { DefinitionName = "Extension_ArtificialWonder_Era4_C", LocalizedName = "W3", EraIndex = 4, Status = "InConstruction", IsInConstruction = true, ClaimedByEmpireIndex = 1 },
                new() { DefinitionName = "Extension_ArtificialWonder_Era5_D", LocalizedName = "Taj Mahal", EraIndex = 5, Status = "Claimed", ClaimedByEmpireIndex = 0 }
            };
            string wondersPanel = EnginePanelInspector.InspectPanel(view, "wonders", null);
            Assert(wondersPanel.Contains("2 Built / 1 InConstruction / 1 Claimed (unplaced) / 0 unclaimed", StringComparison.Ordinal),
                $"Wonders panel must emit native status breakdown when AllArtificialWondersAlreadyClaimed:\n{wondersPanel}");

            // Built Extensions + subset fortification + Expansionist peak note
            var city = new SettlementCompleteState
            {
                SettlementGuid = 810UL, Name = "Cahokia", Status = "City", MainTerritoryIndex = 39,
                AttachedTerritoryIndices = new List<int> { 39, 40 },
                StabilityCurrent = 80f, StabilityTarget = 80f, CurrentPublicOrderState = "Contentment", TargetPublicOrderState = "Contentment"
            };
            for (int i = 0; i < 5; i++)
                city.Districts.Add(new DistrictCompleteState { DistrictGuid = (ulong)(1000 + i), DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", DistrictType = "Extension", Column = i, Row = 1, HealthRatio = 1f, FortificationLevel = 1 });
            for (int i = 0; i < 3; i++)
                city.Districts.Add(new DistrictCompleteState { DistrictGuid = (ulong)(2000 + i), DefinitionName = "Extension_Base_Harbor", LocalizedName = "Harbor", DistrictType = "Extension", Column = i, Row = 2, HealthRatio = 1f, FortificationLevel = 0 });
            view.Settlements.Add(city);

            string fortAlert = EnginePanelInspector.FormatDistrictStatusAlertLine(city);
            Assert(fortAlert.Contains("5/8 healthy extensions at FortificationLevel=1 (100% HP)", StringComparison.Ordinal),
                $"Subset fortification must report fortified/totalExt:\n{fortAlert}");

            string prompt = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"))).PromptMarkdown;
            Assert(prompt.Contains("BuiltExtensions=`8`", StringComparison.Ordinal) &&
                   prompt.Contains("- **Built Extensions (8)**:", StringComparison.Ordinal) &&
                   !prompt.Contains("Built Urban Quarters", StringComparison.Ordinal) &&
                   !prompt.Contains("UrbanQuarters=", StringComparison.Ordinal),
                $"SettlementPromptSection must rename Built Urban Quarters to Built Extensions:\n{prompt}");

            view.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new()
                {
                    DefinitionName = "Fame_EraStar_Expansionist", LocalizedName = "Expansionist Star",
                    LocalizedDescription = "Attach or capture territories (current value: 5)",
                    Orientation = "Expansionist", LocalizedOrientation = "Expansionist",
                    UnlockedLevel = 1, MaxLevel = 3, CurrentScoreExact = 5m, NextThresholdExact = 6m,
                    FameRewardExact = 200m, FameRewardKnown = true
                }
            };
            string culturesPanel = EnginePanelInspector.InspectPanel(view, "cultures", "stars");
            Assert(culturesPanel.Contains("(engine's \"current value\" = historical peak 5; live=2, need +4 live)", StringComparison.Ordinal),
                $"Expansionist below-peak row must clarify engine's current value == historical peak:\n{culturesPanel}");
        });

        run("R28-C-P1-2c & P2 Polish: Siege UI quote dedup, single-unit care quote dedup, occupied FoW/avg notes, war-still-active notifications, and clean status titles", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 240, era: 4);

            // 1. Siege quote dedup
            var besiegedCity = new SettlementCompleteState
            {
                SettlementGuid = 801UL, Name = "Assur", Status = "City", CityFlags = "Besieged",
                Yields = new FimsDto { Industry = 100f },
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    new()
                    {
                        QueueIndex = 0, DefinitionName = "Extension_Base_Food", ProductionCostExact = 200m, InvestedProductionExact = 100m,
                        Presentation = new() { RemainingProductionTurns = 1, ConstructionQueueFrame = 100 }
                    }
                }
            };
            var timing = ConstructionQueueTiming.For(besiegedCity.ConstructionQueue[0], besiegedCity, view);
            Assert(timing.Observation.Contains("UI quote=1t", StringComparison.Ordinal) &&
                   !timing.Observation.Contains("| UI 1t", StringComparison.Ordinal),
                $"Besieged queue observation must not duplicate UI 1t:\n{timing.Observation}");

            // 2. Single-unit care quote dedup
            var army = new ArmyCompleteState
            {
                ArmyGuid = 3753UL, OwnerEmpireIndex = 0, Column = 20, Row = 14, TileIndex = 14 * 76 + 20, TerritoryIndex = 10,
                HealFailureFlags = "PositionNotValid", HealCostKnown = true, HealCostExact = 27m, HealCost = 27f,
                OwnCondition = new OwnArmyConditionDto
                {
                    OwnRosterVerified = true,
                    HealQuote = new FormationCareQuote
                    {
                        ResourceEligibleUnitIds = Array.Empty<ulong>(),
                        MoneyExact = 27m, EnoughMoney = true, EnoughStrategicForOne = false
                    }
                },
                Units = new List<UnitCompleteState>
                {
                    new()
                    {
                        UnitGuid = 9001UL, DefinitionName = "LandUnit_Era4_Common_Musketeers",
                        HealthRatio = 0.5f, CanHealNow = false, HealCost = 27f, HealCostExact = 27m, HealCostKnown = true,
                        HealResourcesMet = false
                    }
                }
            };
            view.Military.OwnArmies.Add(army);
            string healTag = EnginePanelInspector.FormatArmyHealStatusTag(army, view);
            Assert(healTag.Contains("(Cost=27 Money)", StringComparison.Ordinal) &&
                   healTag.Contains("treasury sufficient, but blocked: no candidate meets strategic-resource check", StringComparison.Ordinal) &&
                   !healTag.Contains("Money quote=27", StringComparison.Ordinal),
                $"Single-unit care row must deduplicate identical Cost and Money quote:\n{healTag}");

            // 3. Occupied FoW explanation + EmpireStability avg note
            view.Economy.CityCounts = new EmpireCityCountsDto
            {
                ViewerEmpireIndex = 0, Turn = 240, SandboxFrame = 9800,
                SettlementCount = 2m, CityCount = 2m, OccupiedCityCount = 1m, CapturedCityCount = 0m
            };
            view.Map.VisibleOccupiedCities = new List<OccupiedCityObservationDto>();
            var occSb = new System.Text.StringBuilder();
            OccupationReading.AppendPanel(occSb, view);
            string occText = occSb.ToString();
            Assert(occText.Contains("confirmed visible center=0", StringComparison.Ordinal) &&
                   occText.Contains("Fog of War", StringComparison.Ordinal),
                $"OccupationReading must explain FoW when OccupiedCityCount>0 && visible==0:\n{occText}");

            string prompt = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"))).PromptMarkdown;
            Assert(prompt.Contains("avg across 3 cities (2 controlled + 1 occupied)", StringComparison.Ordinal),
                $"CoreAndEconomyPromptSection must note occupied cities in EmpireStability average:\n{prompt}");

            // 4. War-still-active clarification on WarAllOutWarStarted & OpponentMoraleLow
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1, OtherIsAlive = true, IsAtWar = true, DiplomaticState = "War",
                IsFullyKnown = true, TheirWarSupportKnown = true, TheirWarSupport = 0f, TheirWarSupportMaximumExact = 100m
            });
            view.EventsAndNotifications.NotificationCount = 2;
            view.EventsAndNotifications.NotificationsTruncated = false;
            view.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                new() { NotificationId = 1, ViewerEmpireIndex = 0, Turn = 240, ObservedAtTurn = 240, FirstSeenTurn = 240, IsNewThisTurn = true, Priority = "High", Status = "Unread", Category = "WarAllOutWarStarted", PayloadComplete = true, Fields = new() { ["OtherEmpireIndex"] = "1" } },
                new() { NotificationId = 2, ViewerEmpireIndex = 0, Turn = 240, ObservedAtTurn = 240, FirstSeenTurn = 240, IsNewThisTurn = true, Priority = "Medium", Status = "Unread", Category = "OpponentMoraleLow", PayloadComplete = true, Fields = new() { ["OtherEmpireIndex"] = "1", ["MoralAmount"] = "0" } }
            };
            string notifPanel = EnginePanelInspector.InspectPanel(view, "notifications", null);
            Assert(notifPanel.Contains("(live TheirWarSupport=0/100) (war still active — requires surrender/treaty action to end)", StringComparison.Ordinal),
                $"OpponentMoraleLow at war must clarify war still active:\n{notifPanel}");
            string allOutLine = notifPanel.Split('\n').First(l => l.Contains("WarAllOutWarStarted", StringComparison.Ordinal));
            Assert(allOutLine.Contains("(war still active — requires surrender/treaty action to end)", StringComparison.Ordinal),
                $"WarAllOutWarStarted at war must clarify war still active:\n{allOutLine}");

            // 5. NarrativeEffects omits raw Status_* when localized title + effects are already shown, preserves when effects absent
            var choiceWithFx = new NarrativeChoiceDto
            {
                ChoiceIndex = 0, Title = "Tradition", IsAvailable = true,
                Effects = new List<NarrativeEffectDto>
                {
                    new()
                    {
                        Kind = "SimulationEventEffect_ApplyStatus",
                        DefinitionNames = new List<string> { "Status_City_Conservative13" },
                        EffectiveDurationTurns = 10, DurationIsPermanent = false,
                        EffectLines = new List<string> { "+10 Stability on City" }
                    },
                    new()
                    {
                        Kind = "SimulationEventEffect_ApplyStatus",
                        DefinitionNames = new List<string> { "Status_City_Conservative13" },
                        EffectiveDurationTurns = 10, DurationIsPermanent = false
                    }
                }
            };
            var narLines = NarrativeEffects.Lines(choiceWithFx, live: true);
            Assert(narLines[0].Contains("Status: Conservative [duration=10 turns]", StringComparison.Ordinal) &&
                   !narLines[0].Contains("Status_City_Conservative13", StringComparison.Ordinal) &&
                   narLines[1].Contains("Status: Conservative (Status_City_Conservative13)", StringComparison.Ordinal),
                $"NarrativeEffects must omit raw Status_* when effects are already shown while keeping it when absent:\n0={narLines[0]}\n1={narLines[1]}");
        });

        run("R28-C-P1-3 & Hygiene: [L2.9] army compaction, [L2.4] compact legend, all CliHost <= 970L, Helpers <= 250L, manuals <= 807c, zero secrets", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 356, era: 6);
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 801UL, Name = "Sidon", Status = "City", IsCapital = true,
                Column = 10, Row = 10, TileIndex = 10 * 76 + 10, MainTerritoryIndex = 1, AttachedTerritoryIndices = new() { 1 },
                StabilityCurrent = 90f, StabilityTarget = 90f, CurrentPublicOrderState = "Jubilation", TargetPublicOrderState = "Jubilation"
            });
            for (int i = 0; i < 12; i++)
            {
                bool nonDefault = i == 0;
                view.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = (ulong)(5000 + i), OwnerEmpireIndex = 0, Column = 10 + i, Row = 10, TileIndex = 10 * 76 + 10 + i,
                    TerritoryIndex = 1, MovementSpeed = 4f, CombatStrengthExact = 60m, UpkeepExact = 10m,
                    CanMoveOnWater = !nonDefault, IsOnWater = nonDefault, IsAutoExplore = nonDefault, IsLocked = nonDefault,
                    GoToDestinationTileIndex = nonDefault ? 12 * 76 + 15 : -1,
                    Units = new List<UnitCompleteState>
                    {
                        new() { UnitGuid = (ulong)(6000 + i), DefinitionName = "LandUnit_Era6_Common_Infantry", CombatStrengthExact = 60m, HealthRatio = 1f, MovementRatio = 1f }
                    }
                });
            }

            string prompt = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"))).PromptMarkdown;
            int l29Start = prompt.IndexOf("## [L2.9]", StringComparison.Ordinal);
            Assert(l29Start >= 0, "[L2.9] missing from prompt.");
            string l29 = prompt[l29Start..];

            // Default flags omitted on normal armies, non-default flags preserved on army 5000
            Assert(!l29.Contains("CanWater=`True`", StringComparison.Ordinal) &&
                   !l29.Contains("OnWater=`False`", StringComparison.Ordinal) &&
                   !l29.Contains("AutoExplore=`False`", StringComparison.Ordinal) &&
                   !l29.Contains("Locked=`False`", StringComparison.Ordinal) &&
                   !l29.Contains("GoTo=`None`", StringComparison.Ordinal),
                $"[L2.9] must omit redundant default army flags:\n{l29}");
            Assert(l29.Contains("CanWater=`False`", StringComparison.Ordinal) &&
                   l29.Contains("OnWater=`True`", StringComparison.Ordinal) &&
                   l29.Contains("AutoExplore=`True`", StringComparison.Ordinal) &&
                   l29.Contains("Locked=`True`", StringComparison.Ordinal) &&
                   l29.Contains("GoTo=`(15,12)`", StringComparison.Ordinal),
                $"[L2.9] must preserve every non-default army flag:\n{l29}");
            Assert(!l29.Contains(" — detail: `view_panel(tab=\"military\")`", StringComparison.Ordinal) &&
                   l29.Contains("detail: `view_panel(tab=\"military\")`", StringComparison.Ordinal),
                $"[L2.9] must hoist detail: view_panel(tab=\"military\") once in header instead of repeating per army line:\n{l29}");

            // [L2.4] compact Settlement HUD Legend on live 0.6.20
            string legendLine = prompt.Split('\n').Select(l => l.TrimEnd('\r'))
                .FirstOrDefault(l => l.StartsWith("- **Settlement HUD Legend**:", StringComparison.Ordinal)) ?? string.Empty;
            Assert(legendLine.Length is > 0 and <= 400 &&
                   legendLine.Contains("view_panel(tab=\"cities\")", StringComparison.Ordinal),
                $"Live 0.6.20 [L2.4] must emit compact 1-line Settlement HUD Legend (len={legendLine.Length}): {legendLine}");

            // Strict line caps across ALL CliHost .cs files (<= 970) and manuals (<= 807 chars/line)
            string root = FindRepoRoot();
            var oversizedCli = new List<string>();
            foreach (string cs in Directory.EnumerateFiles(Path.Combine(root, "src", "HumankindArena.CliHost"), "*.cs", SearchOption.AllDirectories))
            {
                int count = File.ReadAllLines(cs).Length;
                if (count > 970)
                    oversizedCli.Add($"{Path.GetRelativePath(root, cs)}({count})");
            }
            Assert(oversizedCli.Count == 0, "CliHost file(s) exceed 970 lines: " + string.Join(", ", oversizedCli));

            int helpersLines = File.ReadAllLines(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "V065FollowupRenderFacts.Helpers.cs")).Length;
            int mapCityLines = File.ReadAllLines(Path.Combine(root, "src", "HumankindArena.CliHost", "Map", "MapCityLens.cs")).Length;
            Assert(helpersLines <= 250, $"V065FollowupRenderFacts.Helpers.cs must stay <= 250 lines (got {helpersLines}).");
            Assert(mapCityLines <= 968, $"MapCityLens.cs must stay <= 968 lines (got {mapCityLines}).");

            var longManualLines = new List<string>();
            foreach (string md in Directory.EnumerateFiles(Path.Combine(root, "manuals"), "*.md", SearchOption.AllDirectories))
            {
                string[] mdLines = File.ReadAllLines(md);
                for (int i = 0; i < mdLines.Length; i++)
                {
                    if (mdLines[i].Length > 807)
                        longManualLines.Add($"{Path.GetFileName(md)}:{i + 1}({mdLines[i].Length})");
                }
            }
            Assert(longManualLines.Count == 0, "Manual line(s) exceed 807 chars: " + string.Join(", ", longManualLines));

            // Zero secret patterns in R28 test file & new CliHost files
            var secretRx = new Regex(@"(?:sk-[A-Za-z0-9]{20,}|ghp_[A-Za-z0-9]{20,}|AIza[0-9A-Za-z\-_]{20,})", RegexOptions.CultureInvariant);
            foreach (string path in new[]
            {
                Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "StabilityBreakdownFormatter.cs"),
                Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "MilitaryAndDiplomacyPanels.MinorHelpers.cs"),
                Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "V065FollowupRenderFacts.Tail.cs"),
                Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "Round28CliHostStabilityAirAndPrompt20Tests.cs")
            })
            {
                string text = File.ReadAllText(path);
                Assert(!secretRx.IsMatch(text), $"Secret token detected in {path}.");
            }
        });
    }
}
