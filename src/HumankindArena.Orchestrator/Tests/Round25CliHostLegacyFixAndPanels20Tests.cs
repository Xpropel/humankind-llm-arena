using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 25 Track 2 (CliHost LegacyMercuryDb Fix, NarrativeEffectDto.EffectLines, Tactical/Air/Wonder/Society/Trade Polish &amp; Compaction)
/// deterministic offline verification suite:
/// - C-P0-1: Zero LegacyMercuryDbTables load on live >=0.6.20 Era 0-5 cultures &amp; events views + native LegacyTraitEffects/EmblematicQuarterEffects + MandatoryDecisionService guard;
/// - C-P0-2: NarrativeEffectDto.EffectLines rendering + unresolved {0} placeholder suppression;
/// - C-P0-3: MilitaryPreviewContext.MilitaryRosterReading uses TacticalRules.IsOurPhase without comparing battle-local CurrentTurn to game Meta.Turn;
/// - C-P1-1: Unified AirPatrolCoverageHelper between military:air and military:patrols;
/// - C-P1-2: military nuclear:&lt;sqId&gt;[:x,y] native preview pointer &amp; AirProduction SettlementSpawnLocationIsFull hint;
/// - C-P1-3: Conquered wonders (CurrentEmpireIndex == viewer) preserve active effects + repeated ClaimFlags compaction;
/// - C-P1-5: Era 0 RepealCost contradiction fix (no affordable=True on unknown cost) &amp; GrievanceAlreadyDemanded lock wording;
/// - C-P1-6: DiplomaticTargets marks live-only sub-targets with (live bridge only);
/// - C-P2-1/C-P2-2: Era 0-3 polish, raw-key humanization (TextTables only), deduplication &amp; lossless compaction + strict line caps.
/// </summary>
public static class Round25CliHostLegacyFixAndPanels20Tests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static int CountOccurrences(string text, string needle) =>
        string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)
            ? 0
            : text.Split(new[] { needle }, StringSplitOptions.None).Length - 1;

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

    private static EmpireCompleteHumanView BuildLive0620View(int seat = 1, int turn = 93, int era = 3)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20", GameId = "r25_live_test", LoadId = "r25_load_1",
                EmpireIndex = seat, EmpireName = "Babylonians", Turn = turn, SandboxFrame = 5400,
                WorldWidth = 76, WorldHeight = 43, WorldWrap = true, NumberOfMajorEmpires = 4,
                IsAlive = true, OwnFame = 2150f, OwnFameExact = 2150m, OwnFameRank = 0,
                FameLeaderboardEnabled = true, GameSpeedMultiplier = 1f,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Egyptians", CurrentFactionName = "Civilization_Era1_EgyptianKingdom", Fame = 1800f, FameExact = 1800m, EraIndex = 1, Rank = 1, IsSelf = seat == 0, IsAlive = true },
                    new() { EmpireIndex = 1, EmpireName = "Babylonians", CurrentFactionName = "Civilization_Era1_Babylon", Fame = 2150f, FameExact = 2150m, EraIndex = era, Rank = 0, IsSelf = seat == 1, IsAlive = true },
                    new() { EmpireIndex = 2, EmpireName = "Hittites", CurrentFactionName = "Civilization_Era1_HittiteEmpire", Fame = 1600f, FameExact = 1600m, EraIndex = 1, Rank = 2, IsSelf = seat == 2, IsAlive = true }
                },
                EmpireInfo = new EmpireInfoExtraDto
                {
                    NavalTransportName = "NavalTransport_Era1_Common_TransportRafts"
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = era,
                CurrentEraName = $"Era{era}",
                CurrentFactionName = era == 0 ? "Civilization_Era0_Tribe" : "Civilization_Era1_Babylon",
                CurrentFactionLocalizedName = era == 0 ? "Neolithic Tribe" : "Babylonians",
                AffinityOrientation = era == 0 ? "None" : "Scientist",
                EraStarsEarned = 3,
                EraStarsRequired = 7,
                IsNextEraUnlocked = era < 6,
                HistoricalFactionNames = era == 0
                    ? new List<string> { "Civilization_Era0_Tribe" }
                    : new List<string> { "Civilization_Era0_Tribe", "Civilization_Era1_Babylon" }
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 500f, MoneyStockExact = 500m, MoneyNet = 25f, MoneyNetExact = 25m,
                InfluenceStock = 300f, InfluenceStockExact = 300m, InfluenceNet = 18f, InfluenceNetExact = 18m,
                ResearchNet = 40f, ResearchNetExact = 40m, FaithTotal = 12f, FaithTotalExact = 12m,
                Stability = 90f, CityCap = 3, CityCountingTowardCap = 0
            },
            CultureAndCivics = new CultureAndCivicsState
            {
                CivicEffectsPopulatedByBridge = true,
                AxesUnlocked = era > 0
            },
            Diplomacy = new DiplomacyCompleteState
            {
                GrievanceViewerEmpireIndex = seat,
                ExpansionActive = true
            },
            EventsAndNotifications = new EventsAndNotificationsState
            {
                NarrativeListComplete = true
            },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                ExploredTileCount = 120,
                VisibleTileCount = 60
            }
        };
    }

    public static int RunStandalone()
    {
        int passed = 0;
        var failures = new List<string>();
        Console.WriteLine("=== RUNNING ROUND 25 TRACK 2 (CLIHOST LEGACY FIX & PANELS) TESTS ===");
        Run((name, test) =>
        {
            try
            {
                test();
                passed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                failures.Add($"{name}: {ex.Message}");
                Console.WriteLine($"  [FAIL] {name} -> {ex.Message}");
            }
        });
        Console.WriteLine($"=== ROUND 25 TRACK 2 SUMMARY: {passed} PASSED, {failures.Count} FAILED ===");
        return failures.Count == 0 ? 0 : 1;
    }

    public static void Run(Action<string, Action> run)
    {
        run("R25-C-P0-1: Era 0-5 live 0.6.20 cultures & events views keep LegacyMercuryDbTables unloaded and surface native LegacyTraitEffects", () =>
        {
            OfficialEnglishLocalization.ResetLegacyMercuryDbForTest();
            long beforeAccess = OfficialEnglishLocalization.LegacyMercuryDbAccessCount;

            for (int era = 0; era <= 5; era++)
            {
                var view = BuildLive0620View(seat: 1, turn: 20 + era * 25, era: era);
                view.EraAndCulture.EraStarsEarned = era == 0 ? 1 : 7;
                view.EraAndCulture.EraStarsRequired = era == 0 ? 1 : 7;
                view.EraAndCulture.NextEraCultureOptions = new List<NextCultureOptionDto>
                {
                    new()
                    {
                        FactionName = $"Civilization_Era{era + 1}_Assyria",
                        LocalizedName = "Assyrians",
                        Orientation = "Expansionist",
                        EraIndex = era + 1,
                        Status = "Unlocked",
                        IsAvailable = true,
                        LegacyTraits = new List<CultureDefinitionReference>
                        {
                            new() { DefinitionName = "LegacyTrait_Era1_Assyria", LocalizedName = "Raiders" }
                        },
                        LegacyTraitEffects = new List<string>
                        {
                            "+100% Ransack gains on Armies",
                            "+1 Land Movement Speed on Armies",
                            "ExtensionDistrictsCount +1"
                        },
                        EmblematicQuarters = new List<CultureDefinitionReference>
                        {
                            new() { DefinitionName = "Extension_Era1_Assyria", LocalizedName = "Dunnu" }
                        },
                        EmblematicQuarterEffects = new List<string>
                        {
                            "+15 District Fortification",
                            "+1 Influence on District"
                        },
                        EmblematicUnits = new List<CultureDefinitionReference>
                        {
                            new() { DefinitionName = "LandUnit_Era1_Assyria_AssyrianRaiders", LocalizedName = "Assyrian Raiders" }
                        }
                    }
                };
                view.EventsAndNotifications.HasPendingNarrativeChoice = true;
                view.EventsAndNotifications.NarrativeListComplete = true;
                view.EventsAndNotifications.PendingNarrativeEvents = new List<NarrativeEventDto>
                {
                    new()
                    {
                        EventGuid = 5501UL, DefinitionName = "NarrativeEvent_Regular266", Title = "Bounty Harvest",
                        ViewerEmpireIndex = view.Meta.EmpireIndex, ObservedAtTurn = view.Meta.Turn, ObservedLoadId = view.Meta.LoadId,
                        TriggerTurn = view.Meta.Turn,
                        Choices = new List<NarrativeChoiceDto>
                        {
                            new()
                            {
                                ChoiceIndex = 0, Title = "Celebrate", IsAvailable = true, FailureFlags = "None",
                                EffectLines = null, IdeologyEffectSummary = null,
                                Effects = new List<NarrativeEffectDto>
                                {
                                    new()
                                    {
                                        Kind = "SimulationEventEffect_ApplyStatus",
                                        DefinitionNames = new List<string> { "Status_City_Overproduction23" },
                                        EffectiveDurationTurns = 10,
                                        DurationIsPermanent = false,
                                        TargetScope = "Capital City",
                                        EffectLines = new List<string> { "+20% Industry on Cities" }
                                    }
                                }
                            }
                        }
                    }
                };

                string culturesFull = EnginePanelInspector.InspectPanel(view, "cultures", null);
                string culturesOpts = EnginePanelInspector.InspectPanel(view, "cultures", "options");
                string eventsPanel = EnginePanelInspector.InspectPanel(view, "events", null);
                string prompt = TurnPromptAssembler.Assemble(view, new ManualRepository()).PromptMarkdown;

                Assert(culturesFull.Contains("+100% Ransack gains on Armies", StringComparison.Ordinal) &&
                       culturesFull.Contains("+15 District Fortification", StringComparison.Ordinal) &&
                       !culturesFull.Contains("RansackBountyGlobalFactor", StringComparison.Ordinal) &&
                       !culturesFull.Contains("ExtensionDistrictsCount", StringComparison.Ordinal),
                    $"Era {era} cultures panel must render native LegacyTraitEffects/EmblematicQuarterEffects cleanly:\n{culturesFull}");
                Assert(culturesOpts.Contains("+100% Ransack gains on Armies", StringComparison.Ordinal),
                    $"Era {era} cultures options mismatch:\n{culturesOpts}");
                Assert(eventsPanel.Contains("[duration=10 turns]", StringComparison.Ordinal) &&
                       eventsPanel.Contains("[Scope: Capital City]", StringComparison.Ordinal) &&
                       eventsPanel.Contains("+20% Industry on Cities", StringComparison.Ordinal),
                    $"Era {era} events panel mismatch:\n{eventsPanel}");
                Assert(prompt.Contains("+100% Ransack gains on Armies", StringComparison.Ordinal),
                    $"Era {era} prompt missing native LegacyTraitEffects:\n{prompt}");
            }

            // Direct MandatoryDecisionService.ExpandNarrativeEffectToken(..., allowLegacyDb: false) guard
            string noLegacyStatus = MandatoryDecisionService.ExpandNarrativeEffectToken(
                "Status:Status_City_Overproduction23 for 10t", "NarrativeEvent_Regular266", allowLegacyDb: false);
            string noLegacyTrait = MandatoryDecisionService.ExpandNarrativeEffectToken(
                "LegacyTrait:LegacyTrait_Era0_Food", "NarrativeEvent_Prehistoric_01", allowLegacyDb: false);
            Assert(noLegacyStatus.Contains("Status_City_Overproduction23", StringComparison.Ordinal) &&
                   noLegacyTrait.Contains("LegacyTrait_Era0_Food", StringComparison.Ordinal),
                $"allowLegacyDb:false must still format narrative tokens cleanly: {noLegacyStatus} | {noLegacyTrait}");

            Assert(!OfficialEnglishLocalization.IsLegacyMercuryDbLoaded &&
                   OfficialEnglishLocalization.LegacyMercuryDbAccessCount == beforeAccess,
                $"Live 0.6.20 Era 0-5 cultures/events & allowLegacyDb:false MUST NOT load LegacyMercuryDbTables (loaded={OfficialEnglishLocalization.IsLegacyMercuryDbLoaded}, accesses={OfficialEnglishLocalization.LegacyMercuryDbAccessCount - beforeAccess}).");
        });

        run("R25-C-P0-2: NarrativeEffectDto.EffectLines renders clean modifiers and suppresses unresolved {0} templates", () =>
        {
            var choice = new NarrativeChoiceDto
            {
                ChoiceIndex = 0, Title = "Festival", IsAvailable = true, FailureFlags = "None",
                Effects = new List<NarrativeEffectDto>
                {
                    new()
                    {
                        Kind = "SimulationEventEffect_ApplyStatus",
                        DefinitionNames = new List<string> { "Status_City_Festival" },
                        EffectiveDurationTurns = 8,
                        DurationIsPermanent = false,
                        TargetScope = "All Cities",
                        LocalizedDescription = "{0} on {0} for {0} [Turn]",
                        EffectLines = new List<string>
                        {
                            "+10 Stability on Cities",
                            "+2 Food on Food Farmers Quarter",
                            "ExtensionDistrictsCount +1",
                            "Gain {0} Money"
                        }
                    },
                    new()
                    {
                        Kind = "SimulationEventEffect_ApplyDescriptor",
                        DefinitionNames = new List<string> { "Descriptor_Scholarly" },
                        LocalizedDescription = "+5 Science on Capital",
                        EffectLines = new List<string> { "+5 Science on Capital" }
                    },
                    new()
                    {
                        Kind = "SimulationEventEffect_AddEmpirePermanentFactionTrait",
                        DefinitionNames = new List<string> { "LegacyTrait_Custom" },
                        LocalizedDescription = "Inspires builders across the empire.",
                        EffectLines = new List<string> { "+10% Industry on Cities" }
                    }
                }
            };

            var lines = NarrativeEffects.Lines(choice, live: true);
            Assert(lines.Count == 3, $"Expected 3 effect lines, got {lines.Count}");
            Assert(lines[0].Contains("+10 Stability on Cities", StringComparison.Ordinal) &&
                   lines[0].Contains("+2 Food on Farmers Quarter", StringComparison.Ordinal) &&
                   !lines[0].Contains("{0}", StringComparison.Ordinal) &&
                   !lines[0].Contains("ExtensionDistrictsCount", StringComparison.Ordinal),
                $"Status EffectLines must render cleanly and suppress unresolved {{0}} & bookkeeping formulas: {lines[0]}");
            Assert(CountOccurrences(lines[1], "+5 Science on Capital") == 1,
                $"Duplicate LocalizedDescription must not repeat EffectLines verbatim: {lines[1]}");
            Assert(lines[2].Contains("+10% Industry on Cities", StringComparison.Ordinal) &&
                   lines[2].Contains("Inspires builders across the empire.", StringComparison.Ordinal),
                $"Complementary non-placeholder LocalizedDescription must remain alongside EffectLines: {lines[2]}");
        });

        run("R25-C-P0-3: MilitaryPreviewContext.MilitaryRosterReading counts active Deployment/ContenderRound phases when battle-local CurrentTurn != Meta.Turn", () =>
        {
            // Case A: Turn 147, Deployment with battle-local CurrentTurn = 0 (s2_t147_E1 battleId=7826)
            var vDeploy = BuildLive0620View(seat: 1, turn: 147, era: 4);
            vDeploy.Military.ActiveBattles = new List<BattleCompleteState>
            {
                new()
                {
                    BattleGuid = 7826UL, AttackerEmpireIndex = 1, DefenderEmpireIndex = 2,
                    IsFinished = false, BattleState = BattlePhase.StateDeployment, CurrentRound = -1,
                    ViewerTurn = new BattleViewerTurnDto
                    {
                        EmpireIndex = 1, ViewerRole = "Attacker", OwnGroupRole = "Attacker",
                        BattleState = BattlePhase.StateDeployment, CurrentTurn = 0,
                        PlayerControlEnabled = true, ForceAIControl = false,
                        OwnContenderVerified = true, DeploymentReady = false
                    }
                }
            };
            string readDeploy = EnginePanelInspector.MilitaryRosterReading(vDeploy);
            Assert(readDeploy.Contains("Active battles involving you=1", StringComparison.Ordinal) &&
                   readDeploy.Contains("Deployment or unit input phases for you=1", StringComparison.Ordinal),
                $"Turn 147 Deployment with battle-local CurrentTurn=0 must count as 1 actionable phase: {readDeploy}");

            // Case B: Turn 93, ContenderRound with battle-local CurrentTurn = 1 (t93_E2 battleId=5064)
            var vRound = BuildLive0620View(seat: 2, turn: 93, era: 3);
            vRound.Military.ActiveBattles = new List<BattleCompleteState>
            {
                new()
                {
                    BattleGuid = 5064UL, AttackerEmpireIndex = 0, DefenderEmpireIndex = 2,
                    IsFinished = false, BattleState = BattlePhase.StateContenderRound, CurrentRound = 1,
                    EmpirePlayingIndex = 2,
                    ViewerTurn = new BattleViewerTurnDto
                    {
                        EmpireIndex = 2, ViewerRole = "Defender", OwnGroupRole = "Defender",
                        BattleState = BattlePhase.StateContenderRound, CurrentTurn = 1,
                        PlayerControlEnabled = true, ForceAIControl = false,
                        OwnContenderVerified = true
                    }
                }
            };
            string readRound = EnginePanelInspector.MilitaryRosterReading(vRound);
            Assert(readRound.Contains("Active battles involving you=1", StringComparison.Ordinal) &&
                   readRound.Contains("Deployment or unit input phases for you=1", StringComparison.Ordinal),
                $"Turn 93 ContenderRound with battle-local CurrentTurn=1 must count as 1 actionable phase: {readRound}");

            // Case C: Non-our round must still report 0
            vRound.Military.ActiveBattles[0].EmpirePlayingIndex = 0;
            string readOther = EnginePanelInspector.MilitaryRosterReading(vRound);
            Assert(readOther.Contains("Deployment or unit input phases for you=0", StringComparison.Ordinal),
                $"Opponent's ContenderRound must report 0 actionable phases for viewer: {readOther}");
        });

        run("R25-C-P1-1 & P1-2: Unified air patrol coverage across military:air & military:patrols, nuclear preview pointer, and SettlementSpawnLocationIsFull hint", () =>
        {
            var view = BuildLive0620View(seat: 1, turn: 356, era: 6);
            int tileAirport = 10 * 76 + 12;
            view.Military.AirportTileIndices = new List<int> { tileAirport };
            view.Military.OwnSquadrons = new List<SquadronCompleteState>
            {
                new() { SquadronGuid = 8801UL, OwnerEmpireIndex = 1, TileIndex = tileAirport, Column = 12, Row = 10, UnitCount = 4 }
            };
            // 1 own-covered (Terr#1) + 5 uncovered own (Terr#2..6, where Terr#2 has enemy-only CAP!) + 4 contested (Terr#11 ownArmy, Terr#12 hostileArmy, Terr#13 foreignCAP, Terr#14 ownArmy+hostile)
            view.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 1, OwnerEmpireIndex = 1, SettlementName = "Alpha", Patrolled = true },
                new() { TerritoryIndex = 2, OwnerEmpireIndex = 1, SettlementName = "Beta", Patrolled = true },
                new() { TerritoryIndex = 3, OwnerEmpireIndex = 1, SettlementName = "Gamma" },
                new() { TerritoryIndex = 4, OwnerEmpireIndex = 1, SettlementName = "Delta" },
                new() { TerritoryIndex = 5, OwnerEmpireIndex = 1, SettlementName = "Epsilon" },
                new() { TerritoryIndex = 6, OwnerEmpireIndex = 1, SettlementName = "Zeta" },
                new() { TerritoryIndex = 11, OwnerEmpireIndex = 2 },
                new() { TerritoryIndex = 12, OwnerEmpireIndex = 2 },
                new() { TerritoryIndex = 13, OwnerEmpireIndex = 2, Patrolled = true },
                new() { TerritoryIndex = 14, OwnerEmpireIndex = 2 }
            };
            view.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new() { ArmyGuid = 4001UL, OwnerEmpireIndex = 1, TerritoryIndex = 11, Column = 5, Row = 5, Units = new() { new() { UnitGuid = 1, DefinitionName = "Tank" } } },
                new() { ArmyGuid = 4002UL, OwnerEmpireIndex = 1, TerritoryIndex = 14, Column = 6, Row = 6, Units = new() { new() { UnitGuid = 2, DefinitionName = "Tank" } } }
            };
            view.Military.VisibleForeignArmies = new List<ArmyCompleteState>
            {
                new() { ArmyGuid = 9001UL, OwnerEmpireIndex = 2, TerritoryIndex = 12, IsAtWarWithViewer = true, Column = 7, Row = 7 },
                new() { ArmyGuid = 9002UL, OwnerEmpireIndex = 2, TerritoryIndex = 14, IsAtWarWithViewer = true, Column = 8, Row = 8 }
            };
            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 1, Turn = view.Meta.Turn, SandboxFrame = view.Meta.SandboxFrame,
                TerritoryAirPatrols = new List<TerritoryAirPatrolDto>
                {
                    new() { TerritoryIndex = 1, PatrollingUnitCount = 1, OwnPatrollingUnitGuids = new List<ulong> { 501UL }, ForeignPatrollingUnitCount = 0 },
                    new() { TerritoryIndex = 2, PatrollingUnitCount = 2, OwnPatrollingUnitGuids = new List<ulong>(), ForeignPatrollingUnitCount = 2 },
                    new() { TerritoryIndex = 13, PatrollingUnitCount = 1, OwnPatrollingUnitGuids = new List<ulong>(), ForeignPatrollingUnitCount = 1 },
                    new() { TerritoryIndex = 99, PatrollingUnitCount = 1, OwnPatrollingUnitGuids = new List<ulong> { 501UL }, ForeignPatrollingUnitCount = 0 }
                }
            };
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 701UL, Name = "Alpha", Status = "City", MainTerritoryIndex = 1,
                Districts = new List<DistrictCompleteState> { new() { DefinitionName = "Extension_Base_Airport", TileIndex = tileAirport, Status = "Normal" } },
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = "AirUnit_Era6_Common_Fighter", Category = "Air", IsAvailable = false,
                        FailureFlags = "SettlementSpawnLocationIsFull", ProductionCostExact = 900m
                    }
                }
            });

            string airPanel = EnginePanelInspector.InspectPanel(view, "military", "air");
            var patrolsOutcome = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "patrols", null);
            string milOverview = EnginePanelInspector.InspectPanel(view, "military", null);

            Assert(airPanel.Contains("4 patrolled territories (2 own-covered); 9 uncovered own/contested (5 own, 4 contested)", StringComparison.Ordinal),
                $"military:air must match military:patrols exactly (not counting enemy-only CAP as own-covered & including contested):\n{airPanel}");
            Assert(patrolsOutcome.Succeeded &&
                   patrolsOutcome.Feedback.Contains("Terr#2 (Own: Beta, ForeignCAP=2)", StringComparison.Ordinal) &&
                   patrolsOutcome.Feedback.Contains("Terr#11 (Contested, OwnArmy)", StringComparison.Ordinal) &&
                   patrolsOutcome.Feedback.Contains("Terr#13 (Contested, ForeignCAP=1)", StringComparison.Ordinal),
                $"military:patrols must report matching uncovered own & contested territories:\n{patrolsOutcome.Feedback}");
            Assert(airPanel.Contains("in-city spawn slot full", StringComparison.Ordinal) &&
                   airPanel.Contains("squadronId=8801(4u)", StringComparison.Ordinal) &&
                   airPanel.Contains("change_unit_spawn_position", StringComparison.Ordinal) &&
                   !airPanel.Contains("set_spawn", StringComparison.Ordinal),
                $"AirProduction must emit actionable SettlementSpawnLocationIsFull hint:\n{airPanel}");
            Assert(milOverview.Contains("\"nuclear:<sqId>[:x,y]\"", StringComparison.Ordinal),
                $"military Native Previews must advertise nuclear:<sqId>[:x,y]:\n{milOverview}");
        });

        run("R25-C-P1-3: Conquered wonders preserve active effects & repeated ClaimFlags deduplicate cleanly", () =>
        {
            var view = BuildLive0620View(seat: 1, turn: 356, era: 6);
            view.WondersAndProjects.ClaimAnyWonderFailures = "AllArtificialWondersAlreadyClaimed";
            view.WondersAndProjects.ClaimableWondersTotalCount = 0;
            const string sharedFlags = "AllArtificialWondersAlreadyClaimed|ArtificialWonderAlreadyClaimed|OtherArtificialWonderInConstruction";
            for (int i = 0; i < 9; i++)
            {
                view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
                {
                    DefinitionName = $"Extension_ArtificialWonder_Era2_Conquered{i:00}",
                    LocalizedName = $"Conquered Wonder {i}",
                    EraIndex = 2, Status = "Built", IsBuilt = true,
                    IsClaimedByViewer = false,
                    ClaimerEmpireIndex = 0, ClaimedByEmpireIndex = 0,
                    CurrentEmpireIndex = 1, // conquered by viewer E1!
                    ClaimCheckKnown = true, CanClaimNow = false,
                    ClaimFailureFlags = sharedFlags,
                    EffectLines = new List<string> { $"+{10 + i}% Science on all Cities" }
                });
            }
            for (int j = 0; j < 6; j++)
            {
                view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
                {
                    DefinitionName = $"Extension_ArtificialWonder_Era3_Foreign{j:00}",
                    LocalizedName = $"Foreign Wonder {j}",
                    EraIndex = 3, Status = "Built", IsBuilt = true,
                    IsClaimedByViewer = false,
                    ClaimerEmpireIndex = 2, ClaimedByEmpireIndex = 2,
                    CurrentEmpireIndex = 2,
                    ClaimCheckKnown = true, CanClaimNow = false,
                    ClaimFailureFlags = sharedFlags,
                    EffectLines = new List<string> { "+99% Foreign Only Effect" }
                });
            }

            string panel = EnginePanelInspector.InspectPanel(view, "wonders", null);
            for (int i = 0; i < 9; i++)
                Assert(panel.Contains($"+{10 + i}% Science on all Cities", StringComparison.Ordinal),
                    $"Conquered Wonder {i} (CurrentEmpireIndex==viewer) must keep active effects:\n{panel}");
            Assert(!panel.Contains("+99% Foreign Only Effect", StringComparison.Ordinal),
                $"Foreign-owned built wonders should remain compacted when AllArtificialWondersAlreadyClaimed:\n{panel}");
            Assert(panel.Contains("Common Wonder ClaimFlags", StringComparison.Ordinal) &&
                   CountOccurrences(panel, sharedFlags) == 1,
                $"Repeated ClaimFailureFlags across 15 wonders must be hoisted once (count={CountOccurrences(panel, sharedFlags)}):\n{panel}");
        });

        run("R25-C-P1-5 & P1-6: Era 0 RepealCost omits contradictory affordable=True, GrievanceAlreadyDemanded clarifies linked demand, DiplomaticTargets marks live-only", () =>
        {
            var era0 = BuildLive0620View(seat: 0, turn: 2, era: 0);
            era0.CultureAndCivics.EnactCivicInfluenceCost = null;
            era0.CultureAndCivics.EnactCivicInfluenceCostExact = null;
            era0.CultureAndCivics.CanAffordEnactCivic = true;
            era0.CultureAndCivics.CancelCivicInfluenceCost = null;
            era0.CultureAndCivics.CancelCivicInfluenceCostExact = null;
            era0.CultureAndCivics.CanAffordCancelCivic = true;

            string rules = EnginePanelInspector.InspectPanel(era0, "rules", null);
            string civics = EnginePanelInspector.InspectPanel(era0, "civics", null);
            string prompt = TurnPromptAssembler.Assemble(era0, new ManualRepository()).PromptMarkdown;

            Assert(!rules.Contains("unknown, affordable True", StringComparison.Ordinal) &&
                   rules.Contains("Repeal N/A (no enacted civics).", StringComparison.Ordinal),
                $"Era 0 rules must not print contradictory affordable=True on unknown cost:\n{rules}");
            Assert(!civics.Contains("`unknown` Inf (`CanAfford=True`)", StringComparison.Ordinal) &&
                   civics.Contains("**Repeal Cost**: `N/A` (no enacted civics)", StringComparison.Ordinal),
                $"Era 0 civics must not print CanAfford=True on unknown cost:\n{civics}");
            Assert(!prompt.Contains("unknown` Inf (affordable=True)", StringComparison.Ordinal) &&
                   prompt.Contains("RepealCost=`N/A`", StringComparison.Ordinal),
                $"Era 0 [L2.6] must not print affordable=True on unknown cost:\n{prompt}");

            // Linked Active grievance must NOT say GrievanceNotActive — status is Active
            var dipView = BuildLive0620View(seat: 2, turn: 17, era: 1);
            dipView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 0, OtherEmpireName = "Egyptians", OtherIsAlive = true, IsFullyKnown = true,
                DiplomaticState = "War", IsAtWar = true, WarScoreStatus = "Direct",
                Conflict = new EmbassyConflictDto { ViewerEmpireIndex = 2, PartnerEmpireIndex = 0, RelationState = "War" }
            });
            var linkedGrievance = new GrievanceDto
            {
                Index = 4, AggrievedEmpireIndex = 2, OffenderEmpireIndex = 0,
                Status = "Active", LinkedDemandIndex = 1, GrievanceType = "BorderFriction"
            };
            bool ok = ActionAvailabilityEvaluator.IsGrievanceActionableNow(dipView, linkedGrievance, out string code, out string detail);
            Assert(!ok && code == "GrievanceAlreadyDemanded" &&
                   detail.Contains("Demand #1", StringComparison.Ordinal) &&
                   !detail.Contains("must be `Active`", StringComparison.Ordinal),
                $"Linked Active grievance must report GrievanceAlreadyDemanded, got code='{code}' detail='{detail}'.");

            // DiplomaticTargets live-only annotations (include a direct-war peer so both :morale and :warscore appear)
            dipView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1, OtherEmpireName = "Hittites", OtherIsAlive = true, IsFullyKnown = true,
                DiplomaticState = "War", IsAtWar = true, WarScoreStatus = "Direct",
                MyCurrentWarScoreExact = 75m, TheirCurrentWarScoreExact = 40m,
                Conflict = new EmbassyConflictDto { ViewerEmpireIndex = 2, PartnerEmpireIndex = 1, RelationState = "War" }
            });
            string hint = DiplomaticTargets.Hint(dipView);
            Assert(DiplomaticTargets.Template.Contains("(live bridge only)", StringComparison.Ordinal) &&
                   hint.Contains("\"0:morale\"", StringComparison.Ordinal) &&
                   hint.Contains("\"1:warscore\"", StringComparison.Ordinal) &&
                   hint.Contains("(live bridge only)", StringComparison.Ordinal),
                $"DiplomaticTargets must explicitly mark live-only sub-targets:\nTemplate={DiplomaticTargets.Template}\nHint={hint}");
        });

        run("R25-C-P2: Era 0-3 polish, raw-key humanization, deduplication, and lossless compaction across panels", () =>
        {
            OfficialEnglishLocalization.ResetLegacyMercuryDbForTest();
            long accessBefore = OfficialEnglishLocalization.LegacyMercuryDbAccessCount;

            // (a) Era 0 empire & 0-city cities panel
            var era0 = BuildLive0620View(seat: 0, turn: 2, era: 0);
            era0.Economy.TotalArmiesPopulation = 2;
            era0.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 101UL, OwnerEmpireIndex = 0, IsNomadic = true,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 1, DefinitionName = "Unit_Era0_Tribe" } }
            });
            string emp0 = EnginePanelInspector.InspectPanel(era0, "empire", null);
            string cities0 = EnginePanelInspector.InspectPanel(era0, "cities", null);
            Assert(!emp0.Contains("Era 0 Era0", StringComparison.Ordinal) &&
                   emp0.Contains("Era 0", StringComparison.Ordinal) &&
                   emp0.Contains("Transport Rafts (`NavalTransport_Era1_Common_TransportRafts`)", StringComparison.Ordinal),
                $"Empire panel must eliminate 'Era 0 Era0' and humanize NavalTransport_*:\n{emp0}");
            Assert(!cities0.Contains("Empire Army Food Upkeep Note", StringComparison.Ordinal) &&
                   !cities0.Contains("Settlement HUD Legend", StringComparison.Ordinal),
                $"0-city Era 0 cities panel must omit Army Food Upkeep contradiction & 1.26KB HUD legend:\n{cities0}");

            // (b) Era 3 Medieval (t93_E2) suppresses CanLaunchNuclearStrike=True
            var era3 = BuildLive0620View(seat: 2, turn: 93, era: 3);
            var warRel = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 0, OtherEmpireName = "Egyptians", OtherIsAlive = true, IsFullyKnown = true,
                DiplomaticState = "War", IsAtWar = true, WarScoreStatus = "Direct",
                CanLaunchNuclearStrike = true,
                Conflict = new EmbassyConflictDto { ViewerEmpireIndex = 2, PartnerEmpireIndex = 0, RelationState = "War" },
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "ProposeToSurrender", IsAvailable = false, CanAfford = true, FailureFlags = "WrongSurrenderToOtherState", InfluenceCostExact = 0m }
                },
                ExternalTrade = new TradePartnerStateDto
                {
                    RoadStatus = "Active", TradeFailureFlags = "None",
                    IsLuxuryTradeAllowed = true, IsStrategicTradeAllowed = true,
                    CurrentUpkeepExact = 40m, IncreaseResourceUpkeepExact = 55m, DecreaseResourceUpkeepExact = 28m,
                    Offers = new List<TradedResourceOfferDto>
                    {
                        new()
                        {
                            ResourceName = "Strategic03", ResourceType = "Resource03", LocalizedName = "Iron",
                            IsStrategic = true, AvailableCount = 2, PurchasedCount = 1, AffordableCount = 1,
                            ValidAccesses = new List<TradeResourceSourceDto> { new() { Value = 1, ShortSupply = 0, LeechedResources = 0 } },
                            FrozenAccesses = new List<TradeResourceSourceDto>(),
                            IncreaseTradeFailures = "None", DecreaseTradeFailures = "None"
                        }
                    }
                }
            };
            era3.Diplomacy.MajorRelations.Add(warRel);
            era3.Economy.Resources.Add(new EmpireResourceStateDto
            {
                Name = "Strategic03", MapResourceName = "Resource03", LocalizedName = "Iron",
                IsStrategic = true, HasAppeared = true, IsDiscovered = true, IsExtractionUnlocked = true,
                TotalAccessCount = 1f, ProducedAccessCount = 0m
            });
            era3.Diplomacy.TradeNetwork = new ViewerTradeNetworkDto
            {
                ViewerEmpireIndex = 2,
                OwnTerritories = new List<TradeTerritoryDto>
                {
                    new()
                    {
                        TerritoryIndex = 5, InternalRoadStatus = "Active", HasAccessLedger = true, Imports = 1, Exports = 0,
                        Resources = new List<InternalResourceAccessDto> { new() { ResourceName = "Strategic03", Accesses = 1 } }
                    }
                },
                ActiveTradeRoutes = new List<TradeRouteDetailDto>
                {
                    new()
                    {
                        OriginEmpireIndex = 0, DestinationEmpireIndex = 2, ResourceName = "Strategic03", ResourceType = "Resource03",
                        TradeRoadStatus = "Active", TradedAccessCount = 1, DeliveredAccessCount = 1, IsShortSupplied = true
                    }
                }
            };
            era3.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 5, OwnerEmpireIndex = 2 });

            string dipOverview = EnginePanelInspector.InspectPanel(era3, "diplomacy", null);
            string dipE0 = EnginePanelInspector.InspectPanel(era3, "diplomacy", "0");
            string tradePanel = EnginePanelInspector.InspectPanel(era3, "trade", null);

            Assert(!dipE0.Contains("CanLaunchNuclearStrike=`True`", StringComparison.Ordinal),
                $"Era 3 Medieval without nuclear capability must not print CanLaunchNuclearStrike=True:\n{dipE0}");
            string surrenderGloss = WarNegotiations.FormatLockedActionGloss("ProposeToSurrender", "WrongSurrenderToOtherState").Trim();
            Assert(CountOccurrences(dipE0, surrenderGloss) == 1,
                $"WrongSurrenderToOtherState gloss must not duplicate between ConflictLine and Locked Wartime Actions:\n{dipE0}");
            Assert(!dipOverview.Contains("DropTypeLinkUpkeep=`-28/t`, LinkUpkeepAfterRemovingType=`-28/t`", StringComparison.Ordinal) &&
                   !dipE0.Contains("DropTypeLinkUpkeep=`-28/t`, LinkUpkeepAfterRemovingType=`-28/t`", StringComparison.Ordinal) &&
                   dipOverview.Contains("LinkUpkeepAfterRemovingType=`-28/t`", StringComparison.Ordinal),
                $"DropTypeLinkUpkeep must not duplicate LinkUpkeepAfterRemovingType:\n{dipOverview}\n{dipE0}");
            Assert(tradePanel.Contains("Iron Strategic03 x1", StringComparison.Ordinal) &&
                   tradePanel.Contains("Imports <- E0 (1 route(s)) [EXCHANGE SHORT SUPPLY]", StringComparison.Ordinal),
                $"Trade panel must humanize Strategic03 and hoist [EXCHANGE SHORT SUPPLY] to group header:\n{tradePanel}");
            string? routeLine = tradePanel.Split('\n').FirstOrDefault(l => l.StartsWith("- Resource03 ", StringComparison.Ordinal));
            Assert(routeLine != null && !routeLine.Contains("[EXCHANGE SHORT SUPPLY]", StringComparison.Ordinal),
                $"Individual short=0 route row must not be mislabeled [EXCHANGE SHORT SUPPLY]: {routeLine}");

            // (c) Deployment phase tactical hints, BattleTurnPanel retreat wording, & AllyReinforcementCandidate banner
            var deployBattle = new BattleCompleteState
            {
                BattleGuid = 7826UL, AttackerEmpireIndex = 2, DefenderEmpireIndex = 0,
                IsFinished = false, BattleState = BattlePhase.StateDeployment, CurrentRound = -1,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 2, ViewerRole = "Attacker", OwnGroupRole = "Attacker",
                    BattleState = BattlePhase.StateDeployment, CurrentTurn = 0,
                    PlayerControlEnabled = true, ForceAIControl = false, OwnContenderVerified = true,
                    DeploymentReady = false, CanRetreatNow = null, CanSurrenderNow = false
                }
            };
            era3.Military.ActiveBattles.Add(deployBattle);
            string bPanel = EnginePanelInspector.InspectPanel(era3, "military", "battle:7826");
            Assert(!bPanel.Contains("penultimateTileIndex", StringComparison.Ordinal) &&
                   !bPanel.Contains(":approaches", StringComparison.Ordinal) &&
                   bPanel.Contains("Deployment phase:", StringComparison.Ordinal),
                $"Deployment tactical panel must suppress ContenderRound attack/melee hints:\n{bPanel}");
            Assert(!bPanel.Contains("Retreat=unknown", StringComparison.Ordinal) &&
                   bPanel.Contains("Retreat=not available in Deployment", StringComparison.Ordinal),
                $"Deployment BattleTurnPanel must not print misleading Retreat=unknown:\n{bPanel}");

            var allyBattle = new BattleCompleteState
            {
                BattleGuid = 8899UL, BattleType = null, ArenaSize = -1,
                AttackerEmpireIndex = -1, DefenderEmpireIndex = -1, EmpirePlayingIndex = -1,
                IsFinished = false, BattleState = BattlePhase.StateContenderRound,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 2, ViewerRole = TacticalGuard.ViewerRoleAllyReinforcementCandidate,
                    OwnGroupRole = "Attacker", OwnContenderVerified = false, CurrentTurn = -1,
                    BattleState = BattlePhase.StateContenderRound
                }
            };
            string allyBanner = EnginePanelInspector.FormatBattleCommandRoutingHint(allyBattle, era3);
            Assert(allyBanner.Contains("Ally reinforcement candidate", StringComparison.Ordinal) &&
                   allyBanner.Contains("battle:8899:join:<armyId>:<tile>", StringComparison.Ordinal) &&
                   !allyBanner.Contains("Third-party observer", StringComparison.Ordinal),
                $"AllyReinforcementCandidate must emit clear join banner instead of Third-party observer:\n{allyBanner}");

            // (d) Economy compactManyResources omits OpenOfferCapacity=0 consistently
            for (int r = 1; r <= 9; r++)
            {
                era3.Economy.Resources.Add(new EmpireResourceStateDto
                {
                    Name = $"Luxury{10 + r:00}", MapResourceName = $"Resource{10 + r:00}",
                    LocalizedName = $"Lux{r}", IsStrategic = false, HasAppeared = true, IsDiscovered = true,
                    IsExtractionUnlocked = true, TotalAccessCount = 1f, ProducedAccessCount = 1m
                });
            }
            string econPanel = EnginePanelInspector.InspectPanel(era3, "economy", null);
            Assert(!econPanel.Contains("OpenOfferCapacity=`0`", StringComparison.Ordinal),
                $"Compact economy panel (>=8 resources) must omit OpenOfferCapacity=0 to match legend:\n{econPanel}");

            // (e) Religion panel compacts closed/claimed tenets cleanly on large catalog
            era3.Religion.StateReligionIndex = 0;
            era3.Religion.KnownReligions.Add(new ReligionSummaryDto { ReligionIndex = 0, Name = "Polytheism", Tier = 2, FollowersCount = 80, AdoptedTenetNames = new() { "T0_Own", "T1_Own", "T2_Own" } });
            era3.Religion.Tenets.Add(new TenetDto { DefinitionName = "T0_Own", LocalizedName = "Own T0", TierIndex = 0, OwnerReligionIndex = 0, IsAvailable = false, EffectLines = new() { "+1 Faith on All" } });
            for (int i = 0; i < 12; i++)
            {
                era3.Religion.Tenets.Add(new TenetDto
                {
                    DefinitionName = $"T1_Closed_{i:00}", LocalizedName = $"Closed Tenet {i}", TierIndex = 1,
                    OwnerReligionIndex = i < 4 ? 1 : -1, IsAvailable = i >= 4,
                    EffectLines = new() { $"+{i + 1} Food on All Quarters and long explanatory effect prose that should be compacted away on closed tiers" }
                });
            }
            era3.Religion.Tenets.Add(new TenetDto { DefinitionName = "T3_Open", LocalizedName = "Open Future", TierIndex = 3, OwnerReligionIndex = -1, IsAvailable = true, EffectLines = new() { "+5 Science on Holy Sites" } });
            string relPanel = EnginePanelInspector.InspectPanel(era3, "religion", null);
            Assert(relPanel.Contains("+1 Faith on All", StringComparison.Ordinal) &&
                   relPanel.Contains("+5 Science on Holy Sites", StringComparison.Ordinal) &&
                   relPanel.Contains("Claimed by Others (4)", StringComparison.Ordinal) &&
                   relPanel.Contains("Closed/Unpicked (8; Tier 1 already filled)", StringComparison.Ordinal) &&
                   !relPanel.Contains("long explanatory effect prose", StringComparison.Ordinal),
                $"Religion panel must compact claimed & closed-tier tenets while preserving own & open tenets:\n{relPanel}");

            // (f) military:late_war omits all-false default flags on live 0.6.20 while preserving true/non-zero/unknown
            var lateView = BuildLive0620View(seat: 1, turn: 356, era: 6);
            lateView.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 1, Turn = 356, SandboxFrame = lateView.Meta.SandboxFrame,
                OwnArmyStealthDetails = new List<ArmyStealthDetailDto>
                {
                    new() { ArmyGuid = 7101UL, UncoveredCauseFlags = "StealthValueDepleted", IsWatchingCity = true, IsDecoy = false, IsTrespassingFatal = false, SpyHuntedDamageRatioExact = 0m, IsSpyHuntedFatal = false }
                },
                OwnUnitAttritionDetails = new List<UnitAttritionDetailDto>
                {
                    new() { UnitGuid = 8101UL, OwnerCollectionGuid = 7101UL, HitpointsExact = 75m, TrespassingDamageExact = 0m, LostAtSeaDamageExact = null, SpyHuntDamageExact = 0m, MoneyOnDisbandExact = 0m, IsStealthForBattle = false }
                },
                DistrictCombatDetails = new List<DistrictCombatDetailDto>
                {
                    new() { SettlementGuid = 4001UL, DistrictGuid = 5001UL, TileIndex = 100, IsOwnedByViewer = true, FortificationHealthRatioExact = 1m, FortificationBonusExact = 20m, AntiAirCombatStrengthExact = 100m, BombardmentDamageMultiplierExact = 0.75m, HasTrainStation = false, AllowsShipping = false, IsHolySite = false },
                    new() { SettlementGuid = 4001UL, DistrictGuid = 5002UL, TileIndex = 101, IsOwnedByViewer = true, FortificationHealthRatioExact = 1m, FortificationBonusExact = 20m, AntiAirCombatStrengthExact = 100m, BombardmentDamageMultiplierExact = 0.75m, HasTrainStation = false, AllowsShipping = false, IsHolySite = false }
                }
            };
            var lateRes = LiveLateTelemetryPanel.ReadLateTelemetry(lateView, "military", "late_war", null);
            Assert(lateRes.Succeeded &&
                   lateRes.Feedback.Contains("WatchingCity=`true`", StringComparison.Ordinal) &&
                   lateRes.Feedback.Contains("LostAtSeaDmg=`unknown`", StringComparison.Ordinal) &&
                   !lateRes.Feedback.Contains("Decoy=`false`", StringComparison.Ordinal) &&
                   !lateRes.Feedback.Contains("Rail=`false`", StringComparison.Ordinal) &&
                   !lateRes.Feedback.Contains("StealthForBattle=`false`", StringComparison.Ordinal) &&
                   lateRes.Feedback.Contains("Compact Default Legend", StringComparison.Ordinal),
                $"Live 0.6.20 military:late_war must omit false/0 default flags while preserving true & unknown:\n{lateRes.Feedback}");

            Assert(!OfficialEnglishLocalization.IsLegacyMercuryDbLoaded &&
                   OfficialEnglishLocalization.LegacyMercuryDbAccessCount == accessBefore,
                "All C-P2 humanizations and panel renders on live 0.6.20 views must leave LegacyMercuryDbTables unloaded.");
        });

        run("R25-Hygiene: Track 2 modified & created files obey <= 970 line caps and contain zero synthetic secret prefixes", () =>
        {
            string root = FindRepoRoot();
            string[] track2Files =
            {
                "src/HumankindArena.CliHost/Panels/AirPatrolCoverageHelper.cs",
                "src/HumankindArena.CliHost/Panels/ReligionTenetsPanelHelper.cs",
                "src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.cs",
                "src/HumankindArena.CliHost/Prompts/Sections/CoreAndEconomyPromptSection.cs",
                "src/HumankindArena.CliHost/MandatoryDecisionService.cs",
                "src/HumankindArena.CliHost/NarrativeEffects.cs",
                "src/HumankindArena.CliHost/Panels/MilitaryPreviewContext.cs",
                "src/HumankindArena.CliHost/Panels/AirProduction.cs",
                "src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.cs",
                "src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.Compact.cs",
                "src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs",
                "src/HumankindArena.CliHost/Panels/WondersAndDeedsPanels.cs",
                "src/HumankindArena.CliHost/Panels/WonderClaimCard.cs",
                "src/HumankindArena.CliHost/Panels/LiveSocietyReadout.cs",
                "src/HumankindArena.CliHost/Panels/CurrentRulesPanel.cs",
                "src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs",
                "src/HumankindArena.CliHost/Panels/ReligionAndCivicsPanels.cs",
                "src/HumankindArena.CliHost/Prompts/Sections/SocietyAndWondersPromptSection.cs",
                "src/HumankindArena.CliHost/ActionAvailabilityHelpers.cs",
                "src/HumankindArena.CliHost/Panels/DiplomaticTargets.cs",
                "src/HumankindArena.CliHost/Localization/LocalizationCore.cs",
                "src/HumankindArena.CliHost/Panels/EmpireAndNotificationPanels.cs",
                "src/HumankindArena.CliHost/Panels/SettlementPanels.cs",
                "src/HumankindArena.CliHost/Panels/PanelInspectorCore.cs",
                "src/HumankindArena.CliHost/Panels/WarAndVassalPanels.cs",
                "src/HumankindArena.CliHost/Panels/TacticalPanel.cs",
                "src/HumankindArena.CliHost/Panels/BattleTurnPanel.cs",
                "src/HumankindArena.CliHost/Panels/Batch2PanelRendering.cs",
                "src/HumankindArena.CliHost/Panels/DiplomacyPanel.Compact.cs",
                "src/HumankindArena.CliHost/Panels/WarNegotiations.cs",
                "src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs",
                "src/HumankindArena.CliHost/Panels/TradeNetworkPanel.cs",
                "src/HumankindArena.CliHost/Panels/AirportRequirement.cs",
                "src/HumankindArena.Orchestrator/Tests/Round25CliHostLegacyFixAndPanels20Tests.cs"
            };
            string badSecret = "sk" + "-live";
            string badSecret2 = "sk" + "-ant-";
            foreach (string rel in track2Files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Expected Track 2 file missing: {rel}");
                string[] lines = File.ReadAllLines(full);
                Assert(lines.Length <= 970, $"{rel} has {lines.Length} lines (must be <= 970).");
                string text = string.Join("\n", lines);
                Assert(!text.Contains(badSecret, StringComparison.OrdinalIgnoreCase) &&
                       !text.Contains(badSecret2, StringComparison.OrdinalIgnoreCase),
                    $"{rel} must not contain synthetic secret prefix.");
            }
        });
    }
}
