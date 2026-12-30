using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 26 Track 2 (CliHost DeepSeek R25 UX Friction Fixes A1..A7, Phantom Tool Fixes &amp; Manuals Sync)
/// deterministic offline verification suite:
/// - C-P0-3: AirProduction replaces phantom `set_spawn` with `change_unit_spawn_position`; PanelInspectorCore removes illegal omit-toJob instruction;
/// - C-P1-A1: FormationCareLabels strategic-resource quote clarity, MilitaryRosterDetail army HealFailureFlags on missing-resource units,
///   clean checked-unit summary when complete, and Army 5010 idle care status (`Care: FullHP, NoUpgradeAvailable` + `LockedByBattle`);
/// - C-P1-A2: Expansionist Era Star HighWaterScore vs LiveCityTerritories delta + AllThresholds on every star row;
/// - C-P1-A3: Lifted legacy-trait/tenet/wonder truncation caps, hoisted Common Wonder Effects (>=3 wonders), Taj Mahal unplaced/unbuilt card,
///   and concise AllArtificialWondersAlreadyClaimed banner omitting irrelevant Influence pricing;
/// - C-P1-A4: Battle VisibleUnits localized name + own `#<OwnBattleUnitGuid>`, TextTables-only EmblematicQuarter/Unit localization &amp; live effect enrichment;
/// - C-P1-A5: Squadron `Idle (k/n patrolling)` + `TotalPatrollingAirframes`, confirmed `0 valid placement tiles in this city`, unified `0 silos in city (NoMissileSpawnPointAvailable)`;
/// - C-P1-A6: Economy static 670-char Pollution Mechanics essay removed, `PollutionEndGameTrigger: disabled (Atmosphere/Territory tiers: active)` &amp; `(inactive)` threshold,
///   `NextThreshold=MaxTierReached | TurnsToNext=none`, and view-only `TurnLimit: none (TurnLimit condition disabled)`;
/// - C-P1-A7: Completed NationalProject family (`SatelliteLaunch`) renders `Status=COMPLETE (3/3 stages completed; ...; no remaining stages)`;
/// - C-P1 Manuals &amp; P2 Stale Prose + Zero LegacyMercuryDbTables on live >=0.6.20 + <=970 line caps + zero synthetic secrets.
/// </summary>
public static class Round26CliHostDeepSeekUxAndManuals20Tests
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

    private static EmpireCompleteHumanView BuildLive0620View(int seat = 0, int turn = 180, int era = 3) =>
        new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20", GameId = "r26_live_test", LoadId = "r26_load_1",
                EmpireIndex = seat, EmpireName = "Mississippians", Turn = turn, SandboxFrame = 9200,
                WorldWidth = 76, WorldHeight = 43, WorldWrap = true, NumberOfMajorEmpires = 4,
                IsAlive = true, OwnFame = 4200f, OwnFameExact = 4200m, OwnFameRank = 0,
                FameLeaderboardEnabled = true, GameSpeedMultiplier = 1f,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Mississippians", CurrentFactionName = "Civilization_Era3_Mississippi", Fame = 4200f, FameExact = 4200m, EraIndex = era, Rank = 0, IsSelf = seat == 0, IsAlive = true },
                    new() { EmpireIndex = 1, EmpireName = "Swedes", CurrentFactionName = "Civilization_Era3_KhmerEmpire", Fame = 3900f, FameExact = 3900m, EraIndex = era, Rank = 1, IsSelf = seat == 1, IsAlive = true },
                    new() { EmpireIndex = 2, EmpireName = "Persians", CurrentFactionName = "Civilization_Era3_ByzantineEmpire", Fame = 3500f, FameExact = 3500m, EraIndex = era, Rank = 2, IsSelf = seat == 2, IsAlive = true }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = era, CurrentEraName = $"Era{era}",
                CurrentFactionName = "Civilization_Era3_Mississippi",
                CurrentFactionLocalizedName = "Mississippians",
                AffinityOrientation = "Builder",
                EraStarsEarned = 7, EraStarsRequired = 7, IsNextEraUnlocked = era < 6,
                HistoricalFactionNames = new List<string> { "Civilization_Era0_Tribe", "Civilization_Era3_Mississippi" }
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 5000f, MoneyStockExact = 5000m, MoneyNet = 250f, MoneyNetExact = 250m,
                InfluenceStock = 25000f, InfluenceStockExact = 25000m, InfluenceNet = 180f, InfluenceNetExact = 180m,
                ResearchNet = 320f, ResearchNetExact = 320m, FaithTotal = 140f, FaithTotalExact = 140m,
                Stability = 92f, CityCap = 6, CityCountingTowardCap = 2
            },
            CultureAndCivics = new CultureAndCivicsState { CivicEffectsPopulatedByBridge = true, AxesUnlocked = true },
            Diplomacy = new DiplomacyCompleteState { GrievanceViewerEmpireIndex = seat, ExpansionActive = true },
            EventsAndNotifications = new EventsAndNotificationsState { NarrativeListComplete = true },
            Map = new MapVisionState { HexTilesIncluded = true, ExploredTileCount = 400, VisibleTileCount = 180 }
        };

    public static int RunStandalone()
    {
        int passed = 0;
        var failures = new List<string>();
        Console.WriteLine("=== RUNNING ROUND 26 TRACK 2 (CLIHOST DEEPSEEK UX & MANUALS) TESTS ===");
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
        Console.WriteLine($"=== ROUND 26 TRACK 2 SUMMARY: {passed} PASSED, {failures.Count} FAILED ===");
        return failures.Count == 0 ? 0 : 1;
    }

    public static void Run(Action<string, Action> run)
    {
        run("R26-C-P0-3: Phantom set_spawn replaced with change_unit_spawn_position and PanelInspectorCore removes illegal omit-toJob instruction", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 320, era: 6);
            int tileAirport = 10 * 76 + 12;
            view.Military.AirportTileIndices.Add(tileAirport);
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 8801UL, OwnerEmpireIndex = 0, Column = 12, Row = 10, TileIndex = tileAirport,
                SquadronState = "Idle", UnitCount = 4, OwnRosterVerified = true, IsLockedByBattle = false, IsLockedByAirStrike = false,
                Units = Enumerable.Range(0, 4).Select(i => new UnitCompleteState
                {
                    UnitGuid = (ulong)(8810 + i), DefinitionName = "AirUnit_Era6_Common_JetFighter", LocalizedName = "Jet Fighter",
                    HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = false
                }).ToList()
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 701UL, Name = "Alpha", Status = "City", MainTerritoryIndex = 1,
                Districts = new List<DistrictCompleteState> { new() { DefinitionName = "Extension_Base_Airport", TileIndex = tileAirport, Status = "Normal" } },
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new() { DefinitionName = "AirUnit_Era6_Common_Fighter", Category = "Air", IsAvailable = false, FailureFlags = "SettlementSpawnLocationIsFull", ProductionCostExact = 900m }
                }
            });

            string airPanel = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(airPanel.Contains("change_unit_spawn_position", StringComparison.Ordinal) &&
                   !airPanel.Contains("set_spawn", StringComparison.Ordinal),
                $"AirProduction must recommend change_unit_spawn_position instead of phantom set_spawn:\n{airPanel}");

            string hudLegend = EnginePanelInspector.FormatSettlementHudLegendPanelHeader();
            Assert(!hudLegend.Contains("omit `toJob`", StringComparison.OrdinalIgnoreCase) &&
                   !hudLegend.Contains("omit toJob", StringComparison.OrdinalIgnoreCase) &&
                   hudLegend.Contains("both `job` and `toJob` are required", StringComparison.Ordinal),
                $"PanelInspectorCore HUD legend must require explicit job and toJob:\n{hudLegend}");

            string root = FindRepoRoot();
            foreach (string file in Directory.GetFiles(Path.Combine(root, "src", "HumankindArena.CliHost"), "*.cs", SearchOption.AllDirectories))
            {
                string src = File.ReadAllText(file);
                Assert(!src.Contains("set_spawn", StringComparison.Ordinal), $"{Path.GetFileName(file)} must not mention phantom set_spawn.");
                Assert(!src.Contains("omit `toJob`", StringComparison.Ordinal) && !src.Contains("omit toJob", StringComparison.Ordinal),
                    $"{Path.GetFileName(file)} must not instruct omitting toJob.");
            }
        });

        run("R26-C-P1-A1: Army 3753 non-contradictory InstantHeal quote + PositionNotValid/LockedByBattle flags + Army 5010 idle care status", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 165, era: 3);
            var army3753 = new ArmyCompleteState
            {
                ArmyGuid = 3753UL, OwnerEmpireIndex = 0, Column = 20, Row = 14, TileIndex = 14 * 76 + 20, TerritoryIndex = 9,
                State = "Idle", MovementSpeed = 4f, CombatStrengthExact = 35m, UpkeepExact = 10m, IsLocked = false,
                HealFailureFlags = "PositionNotValid", HealCostKnown = true, HealCostExact = 45m, HealCost = 45f,
                OwnCondition = new OwnArmyConditionDto
                {
                    OwnRosterVerified = true, InHealingArea = false, IsLockedByBattle = false,
                    HealQuote = new FormationCareQuote
                    {
                        MoneyExact = 45m, EnoughMoney = true, EnoughStrategicForOne = false,
                        ResourceEligibleUnitIds = Array.Empty<ulong>()
                    }
                },
                Units = new List<UnitCompleteState>
                {
                    new()
                    {
                        UnitGuid = 9001UL, DefinitionName = "LandUnit_Era3_Common_Knights", LocalizedName = "Knights",
                        HealthRatio = 0.65f, MovementRatio = 1f, LandSpeed = 4f, CombatStrengthExact = 35m,
                        CanHealNow = false, HealResourcesMet = false, HealCostKnown = true, HealCostExact = 45m,
                        HasUpgrade = false
                    }
                }
            };
            var army5010 = new ArmyCompleteState
            {
                ArmyGuid = 5010UL, OwnerEmpireIndex = 0, Column = 22, Row = 14, TileIndex = 14 * 76 + 22, TerritoryIndex = 10,
                State = "Idle", MovementSpeed = 4f, CombatStrengthExact = 40m, UpkeepExact = 10m, IsLocked = true,
                OwnCondition = new OwnArmyConditionDto { OwnRosterVerified = true, IsLockedByBattle = true },
                Units = new List<UnitCompleteState>
                {
                    new()
                    {
                        UnitGuid = 9002UL, DefinitionName = "LandUnit_Era3_Common_Pikemen", LocalizedName = "Pikemen",
                        HealthRatio = 1f, MovementRatio = 1f, LandSpeed = 4f, CombatStrengthExact = 40m,
                        HasUpgrade = false
                    }
                }
            };
            var armyUnobserved = new ArmyCompleteState
            {
                ArmyGuid = 5099UL, OwnerEmpireIndex = 0, Column = 23, Row = 14, TileIndex = 14 * 76 + 23, TerritoryIndex = 10,
                State = "Idle", Units = new List<UnitCompleteState> { new() { UnitGuid = 9003UL, DefinitionName = "LandUnit_Era1_Common_Warrior" } }
            };
            view.Military.OwnArmies.AddRange(new[] { army3753, army5010, armyUnobserved });

            string quote = EnginePanelInspector.VerifiedCareQuote(army3753, view, upgrade: false);
            Assert(quote == "Money quote=45 (treasury sufficient, but blocked: no candidate meets strategic-resource check)" &&
                   !quote.Contains("Treasury covers this quote", StringComparison.Ordinal),
                $"VerifiedCareQuote must not say 'Treasury covers this quote' when EnoughStrategicForOne==false: {quote}");

            string unitStatus = EnginePanelInspector.FormatUnitCareStatusWithReason(army3753, army3753.Units[0], upgrade: false);
            Assert(unitStatus.Contains("Missing required resources", StringComparison.Ordinal) &&
                   unitStatus.Contains("PositionNotValid", StringComparison.Ordinal),
                $"FormatUnitCareStatusWithReason must append army HealFailureFlags even when HealResourcesMet==false: {unitStatus}");

            string careRow = EnginePanelInspector.FormatArmyHealStatusTag(army3753, view);
            Assert(careRow.Contains("PositionNotValid", StringComparison.Ordinal) &&
                   careRow.Contains("0/1 damaged ready", StringComparison.Ordinal) &&
                   !careRow.Contains("among your checked units only", StringComparison.Ordinal) &&
                   !careRow.Contains("Treasury covers this quote", StringComparison.Ordinal),
                $"Complete checked roster must omit 'among your checked units only' and show PositionNotValid + clean quote: {careRow}");

            string milOverview = EnginePanelInspector.InspectPanel(view, "military", null);
            string army5010Detail = EnginePanelInspector.InspectPanel(view, "military", "5010");
            Assert(milOverview.Contains("Care: FullHP, NoUpgradeAvailable, LockedByBattle", StringComparison.Ordinal) &&
                   army5010Detail.Contains("- Care: FullHP, NoUpgradeAvailable, LockedByBattle", StringComparison.Ordinal),
                $"Army 5010 with FullHP + NoUpgradeAvailable + LockedByBattle must emit compact care status:\n{milOverview}\n---\n{army5010Detail}");

            // Unobserved null HealthRatio/HasUpgrade must NOT fabricate FullHP/NoUpgradeAvailable.
            string army5099Detail = EnginePanelInspector.InspectPanel(view, "military", "5099");
            Assert(!army5099Detail.Contains("Care: FullHP", StringComparison.Ordinal) &&
                   !army5099Detail.Contains("NoUpgradeAvailable", StringComparison.Ordinal),
                $"Unobserved unit care fields must not fabricate FullHP/NoUpgradeAvailable:\n{army5099Detail}");

            // When EnoughStrategicForOne == true and EnoughMoney == true, 'Treasury covers this quote' still emits.
            army3753.OwnCondition.HealQuote.EnoughStrategicForOne = true;
            army3753.OwnCondition.HealQuote.ResourceEligibleUnitIds = new[] { 9001UL };
            string readyQuote = EnginePanelInspector.VerifiedCareQuote(army3753, view, upgrade: false);
            Assert(readyQuote.Contains("Treasury covers this quote", StringComparison.Ordinal),
                $"Valid strategic-resource quote must retain 'Treasury covers this quote': {readyQuote}");
        });

        run("R26-C-P1-A2: Expansionist HighWaterScore vs LiveCityTerritories delta and AllThresholds on every Era Star row", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 180, era: 3);
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 801UL, Name = "Cahokia", Status = "City",
                MainTerritoryIndex = 39, AttachedTerritoryIndices = new List<int> { 40 }
            });
            view.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new()
                {
                    DefinitionName = "Fame_EraStar_Expansionist", LocalizedName = "Expansionist Star",
                    Orientation = "Expansionist", LocalizedOrientation = "Expansionist",
                    UnlockedLevel = 1, MaxLevel = 3, CurrentScoreExact = 5m, NextThresholdExact = 6m,
                    AllThresholdsExact = new List<decimal?> { 3m, 6m, 9m }, FameRewardExact = 200m, FameRewardKnown = true
                },
                new()
                {
                    DefinitionName = "Fame_EraStar_Builder", LocalizedName = "Builder Star",
                    Orientation = "Builder", LocalizedOrientation = "Builder",
                    UnlockedLevel = 0, MaxLevel = 3, CurrentScoreExact = 20m, NextThresholdExact = 23m,
                    AllThresholdsExact = new List<decimal?> { 23m, 27m, 31m }, FameRewardExact = 100m, FameRewardKnown = true
                }
            };

            string panel = EnginePanelInspector.InspectPanel(view, "cultures", "stars");
            Assert(panel.Contains("HighWaterScore=5/6 (L1; LiveCityTerritories=2 [#39,#40] — non-decreasing peak, need +4 live City territories to reach 6 for L2)", StringComparison.Ordinal),
                $"Expansionist below-peak row must clearly report HighWaterScore vs LiveCityTerritories delta:\n{panel}");
            Assert(panel.Contains("| Thresholds: L1:3, L2:6, L3:9", StringComparison.Ordinal) &&
                   panel.Contains("| Thresholds: L1:23, L2:27, L3:31", StringComparison.Ordinal),
                $"Every Era Star row must append AllThresholds:\n{panel}");
        });

        run("R26-C-P1-A3: Lifted legacy-trait/tenet/wonder caps, hoisted Holy Site wonder clauses, Taj Mahal unplaced card, and AllArtificialWondersAlreadyClaimed banner", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 210, era: 4);
            string longPirateTrait = "+2 Combat Strength on Naval Units during raids and boarding actions; +50% Ransack gains on coastal Districts and Harbors; Naval Units gain Stealth in Deep Water and ignore Zone of Control when starting movement adjacent to an enemy coast; +1 Naval Movement Speed on all embarked armies and privateers across the empire";
            string longTenet = "+2 Science per Research Quarter on Cities following your State Religion, +2 Faith per Holy Site on every controlled territory, and +10 Stability on all Cities with a Commons Quarter or Harbor connected by sea trade routes";

            view.EraAndCulture.NextEraCultureOptions = new List<NextCultureOptionDto>
            {
                new()
                {
                    FactionName = "Civilization_Era4_CaribbeanPirates", LocalizedName = "Caribbean Pirates",
                    Orientation = "Militarist", EraIndex = 4, Status = "Unlocked", IsAvailable = true,
                    LegacyTraits = new List<CultureDefinitionReference> { new() { DefinitionName = "LegacyTrait_Era4_CaribbeanPirates", LocalizedName = "Buccaneers" } },
                    LegacyTraitEffects = new List<string> { longPirateTrait }
                }
            };
            view.Religion = new ReligionCompleteState
            {
                StateReligionIndex = 0, StateReligionName = "Solarism", TenetsEffectsPopulatedByBridge = true,
                KnownReligions = new List<ReligionSummaryDto> { new() { ReligionIndex = 0, Name = "Solarism", LeaderEmpireIndex = 0, Tier = 2, FollowersCount = 30 } },
                Tenets = new List<TenetDto>
                {
                    new() { DefinitionName = "Tenet_T2_Long", LocalizedName = "Sacred Seas", TierIndex = 2, OwnerReligionIndex = 0, EffectLines = new List<string> { longTenet } }
                }
            };

            string culturesPanel = EnginePanelInspector.InspectPanel(view, "cultures", "options");
            string prompt = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"))).PromptMarkdown;
            Assert(culturesPanel.Contains(longPirateTrait, StringComparison.Ordinal),
                $"Cultures panel must not truncate long legacy trait:\n{culturesPanel}");
            Assert(prompt.Contains("ignore Zone of Control", StringComparison.Ordinal) &&
                   prompt.Contains(longTenet, StringComparison.Ordinal),
                $"Prompt must lift 140-char truncation on legacy traits and adopted tenets:\n{prompt}");

            // Wonders: 4 Holy Site wonders with shared verbose clauses + Taj Mahal Claimed (unplaced/unbuilt) + AllArtificialWondersAlreadyClaimed
            string sharedHoly1 = "Acts as a Holy Site for your State Religion, generating +20 Faith and spreading religious pressure to adjacent territories";
            string sharedHoly2 = "Counts toward your empire's Holy Site limit and grants +20 Stability in the host City when constructed";
            view.WondersAndProjects.ClaimAnyWonderFailures = "AllArtificialWondersAlreadyClaimed";
            view.WondersAndProjects.ClaimableWondersTotalCount = 0;
            view.WondersAndProjects.WonderClaimInfluenceThreshold = 24450f;
            for (int i = 0; i < 4; i++)
            {
                view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
                {
                    DefinitionName = $"Extension_ArtificialWonder_Era3_Holy{i}",
                    LocalizedName = $"Grand Cathedral {i}", EraIndex = 3, Status = "Built", IsBuilt = true,
                    IsClaimedByViewer = true, ClaimerEmpireIndex = 0, ClaimedByEmpireIndex = 0, CurrentEmpireIndex = 0,
                    ClaimCheckKnown = true, CanClaimNow = false, IsHolySite = true,
                    ClaimFailureFlags = "AllArtificialWondersAlreadyClaimed",
                    EffectLines = new List<string>
                    {
                        sharedHoly1,
                        sharedHoly2,
                        $"Unique bonus #{i}: +{5 + i}% Faith and +{10 + i} Industry on all Cities with a Religious District and +2 Influence per Territory following your State Religion across the entire empire"
                    }
                });
            }
            var taj = new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era4_TajMahal", LocalizedName = "Taj Mahal",
                EraIndex = 4, Status = "Claimed", IsBuilt = false, IsInConstruction = false,
                ClaimerEmpireIndex = 2, ClaimedByEmpireIndex = 2, CurrentEmpireIndex = 2,
                ClaimCheckKnown = true, CanClaimNow = false,
                ClaimFailureFlags = "AllArtificialWondersAlreadyClaimed"
            };
            view.WondersAndProjects.ArtificialWonders.Add(taj);

            string tajCard = EnginePanelInspector.WonderClaimCard(view, taj);
            Assert(tajCard.Contains("Status=Claimed (unplaced/unbuilt) | ClaimedBy=E2", StringComparison.Ordinal) &&
                   !tajCard.Contains("CurrentOwner=E2", StringComparison.Ordinal),
                $"Unplaced/unbuilt Taj Mahal card must clarify unplaced/unbuilt and omit redundant CurrentOwner:\n{tajCard}");

            string wondersPanel = EnginePanelInspector.InspectPanel(view, "wonders", null);
            Assert(wondersPanel.Contains("All Artificial Wonders have been claimed (ClaimAny=LOCKED(AllArtificialWondersAlreadyClaimed))", StringComparison.Ordinal) &&
                   !wondersPanel.Contains("24450", StringComparison.Ordinal) &&
                   !wondersPanel.Contains("*Engine Rule*", StringComparison.Ordinal),
                $"AllArtificialWondersAlreadyClaimed must emit concise banner and omit irrelevant 24450 Inf & Engine Rule block:\n{wondersPanel}");
            Assert(wondersPanel.Contains("*Common Wonder Effects*", StringComparison.Ordinal) &&
                   wondersPanel.Contains("[+CommonHolySiteFx]", StringComparison.Ordinal) &&
                   CountOccurrences(wondersPanel, sharedHoly1) == 1 &&
                   CountOccurrences(wondersPanel, sharedHoly2) == 1 &&
                   wondersPanel.Contains("Unique bonus #3:", StringComparison.Ordinal) &&
                   wondersPanel.Contains("across the entire empire", StringComparison.Ordinal),
                $"Shared Holy Site wonder clauses must hoist once and keep all unique effects untruncated:\n{wondersPanel}");
        });

        run("R26-C-P1-A4: Battle VisibleUnits localized names & own #GUID + TextTables-only EmblematicQuarter/Unit localization & settlement effect enrichment", () =>
        {
            OfficialEnglishLocalization.ResetLegacyMercuryDbForTest();
            long beforeLegacy = OfficialEnglishLocalization.LegacyMercuryDbAccessCount;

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
                        IsVisibleToViewer = true, CombatHealthRatio = 0.85f
                    },
                    new()
                    {
                        EmpireIndex = 1, OwnBattleUnitGuid = 9999UL, // spoofed GUID on enemy must never leak!
                        DefinitionName = "LandUnit_Era1_Common_Warrior", LocalizedName = "Warriors",
                        State = "Idle", TileIndex = 22 * 76 + 15, Column = 15, Row = 22,
                        IsVisibleToViewer = true, CombatHealthRatio = 1f
                    }
                }
            };
            string visTag = EnginePanelInspector.FormatVisibleBattleUnitsTag(battle, view);
            Assert(visTag.Contains("E0:Horsemen[bu=5191]:Idle@(14,22)(HP=85%)", StringComparison.Ordinal) &&
                   visTag.Contains("E1:Warriors:Idle@(15,22)(HP=100%)", StringComparison.Ordinal) &&
                   !visTag.Contains("9999", StringComparison.Ordinal),
                $"VisibleUnits must include localized unit name and viewer-only [bu=OwnBattleUnitGuid]:\n{visTag}");

            view.EraAndCulture.CurrentEmblematicQuarterNames = new List<string> { "Extension_Era3_Mississippi" };
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 801UL, Name = "Cahokia", Status = "City",
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = "Extension_Era3_Mississippi", LocalizedName = "Sacred Mound",
                        EffectLines = new List<string> { "+3 Industry on Religious District", "+3 Faith on District" }
                    }
                }
            });
            view.EraAndCulture.NextEraCultureOptions = new List<NextCultureOptionDto>
            {
                new()
                {
                    FactionName = "Civilization_Era3_FrankishKingdom", LocalizedName = "Franks",
                    Orientation = "Aesthete", EraIndex = 3, Status = "Unlocked", IsAvailable = true,
                    EmblematicUnitNames = new List<string> { "LandUnit_Era3_FrankishKingdom_CapetianKnights" }
                }
            };

            string expectedEuLabel = OfficialEnglishLocalization.FormatDefinitionLabel(null, "LandUnit_Era3_FrankishKingdom_CapetianKnights");
            string cultures = EnginePanelInspector.InspectPanel(view, "cultures", null);
            Assert(cultures.Contains("Sacred Mound (`Extension_Era3_Mississippi`): +3 Industry on Religious District; +3 Faith on District", StringComparison.Ordinal) &&
                   cultures.Contains($"- Emblematic Units: {expectedEuLabel}", StringComparison.Ordinal) &&
                   (string.IsNullOrEmpty(OfficialEnglishLocalization.ResolveOfficialTitle("LandUnit_Era3_FrankishKingdom_CapetianKnights")) ||
                    !expectedEuLabel.StartsWith("`", StringComparison.Ordinal)),
                $"Cultures panel must localize EmblematicQuarter + enrich from settlement catalog and localize EmblematicUnitNames:\n{cultures}");
            Assert(!OfficialEnglishLocalization.IsLegacyMercuryDbLoaded &&
                   OfficialEnglishLocalization.LegacyMercuryDbAccessCount == beforeLegacy,
                "Live 0.6.20 A4 rendering must NEVER load LegacyMercuryDbTables.");
        });

        run("R26-C-P1-A5: Squadron Idle (k/n patrolling) + TotalPatrollingAirframes, confirmed 0 valid placement tiles, unified 0-silo wording", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 320, era: 6);
            int airTile = 10 * 76 + 10;
            int siloTile = 12 * 76 + 15;
            view.Military.AirportTileIndices.Add(airTile);
            view.Military.MissileSiloTileIndices.Add(siloTile);
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 43601UL, OwnerEmpireIndex = 0, Column = 10, Row = 10, TileIndex = airTile, TerritoryIndex = 1,
                SquadronState = "Idle", UnitCount = 4, OwnRosterVerified = true, IsLockedByBattle = false, IsLockedByAirStrike = false,
                CombatStrengthExact = 77m, AttackRange = 20f, HealthRatio = 1f, MovementRatio = 1f,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 101UL, DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", LocalizedName = "Multirole Fighter", HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = true },
                    new() { UnitGuid = 102UL, DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", LocalizedName = "Multirole Fighter", HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = true },
                    new() { UnitGuid = 103UL, DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", LocalizedName = "Multirole Fighter", HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = false },
                    new() { UnitGuid = 104UL, DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", LocalizedName = "Multirole Fighter", HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = false }
                }
            });
            for (int c = 0; c < 4; c++)
            {
                var districts = c == 0
                    ? new List<DistrictCompleteState>
                    {
                        new() { DefinitionName = "Extension_Base_Airport", TileIndex = airTile, Status = "Normal" },
                        new() { DefinitionName = "Extension_Base_MissileSilo", TileIndex = siloTile, Status = "Normal" }
                    }
                    : new List<DistrictCompleteState>();
                view.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = (ulong)(900 + c), Name = $"City{c}", Status = "City",
                    Districts = districts,
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new()
                        {
                            DefinitionName = "Extension_Base_MissileSilo", Category = "Missile", IsPositionable = true, IsAvailable = true,
                            ValidPlacementTilesTotalCount = 0, ValidPlacementTilesTruncated = false, ProductionCostExact = 1100m
                        },
                        new()
                        {
                            DefinitionName = "Extension_Base_Airfield", Category = "Air", IsPositionable = true, IsAvailable = true,
                            ValidPlacementTilesTotalCount = 0, ValidPlacementTilesTruncated = true, ProductionCostExact = 600m
                        },
                        new()
                        {
                            DefinitionName = "AirUnit_Era6_Common_CruiseMissile", Category = "Missile", IsPositionable = false,
                            IsAvailable = c == 0, FailureFlags = c == 0 ? "None" : "NoMissileSpawnPointAvailable", ProductionCostExact = 1000m
                        }
                    }
                });
            }

            string airPanel = EnginePanelInspector.InspectPanel(view, "military", "air");
            string milPanel = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(airPanel.Contains("TotalPatrollingAirframes=2", StringComparison.Ordinal) &&
                   airPanel.Contains("Partial CAP (2/4 patrolling, 2 idle)", StringComparison.Ordinal) &&
                   milPanel.Contains("TotalPatrollingAirframes=`2`", StringComparison.Ordinal) &&
                   milPanel.Contains("State=`Partial CAP (2/4 patrolling, 2 idle)`", StringComparison.Ordinal),
                $"Air & Military panels must show Partial CAP patrolling count without contradictory raw=Idle and TotalPatrollingAirframes:\n{airPanel}\n---\n{milPanel}");
            Assert(airPanel.Contains("0 valid placement tiles for new/additional build in this city: Extension_Base_MissileSilo", StringComparison.Ordinal) &&
                   airPanel.Contains("No buildable site in snapshot: Extension_Base_Airfield", StringComparison.Ordinal),
                $"Confirmed 0-site facilities must say '0 valid placement tiles for new/additional build in this city' while truncated ones keep 'No buildable site in snapshot':\n{airPanel}");
            Assert(CountOccurrences(airPanel, "0 silos in city (NoMissileSpawnPointAvailable)") == 3 &&
                   !airPanel.Contains("0 built silos", StringComparison.Ordinal),
                $"All 3 zero-silo cities must use unified '0 silos in city (NoMissileSpawnPointAvailable)' wording:\n{airPanel}");
        });

        run("R26-C-P1-A6: Pollution EndGame-disabled framing, MaxTierReached NextThreshold, and view-only speed_endgame TurnLimit disabled", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 356, era: 6);
            view.Meta.EndGame = new EndGameStatusDto
            {
                ActiveDefinitionName = "EndGameDefinition_LastHumanStanding",
                IsEndless = false,
                Conditions = new List<EndGameConditionDto>
                {
                    new() { TypeName = "EmpireEliminated", IsEnabled = true },
                    new() { TypeName = "Pollution", IsEnabled = false }
                }
            };
            view.Economy.PollutionEnabled = false;
            view.Economy.EmpirePollutionStockExact = 1200m;
            view.Economy.EmpirePollutionNetExact = 35m;
            view.Economy.GlobalPollutionStockExact = 18500m;
            view.Economy.GlobalPollutionNetExact = 140m;
            view.Economy.GlobalEndGamePollutionThresholdExact = 30000m;
            view.Economy.GlobalLowPollutionThresholdExact = 15000m;
            view.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 356, SandboxFrame = 9200,
                ClimateAndTimeline = new ClimateAndTimelineDto
                {
                    IsPollutionDisabled = true, HasWorldPollutionStarted = true,
                    AtmospherePollutionLevel = 2, AtmospherePollutionLevelName = "High Pollution",
                    AtmospherePollutionStatusName = "Climate_L2",
                    WorldAtmospherePollutionStockExact = 18500m, WorldAtmospherePollutionNetExact = 140m,
                    NextAtmospherePollutionThresholdExact = null, TurnsToNextAtmosphereThresholdExact = null,
                    EndGamePollutionThresholdExact = 30000m, AtmosphereWorldSizeFactorExact = 1.5m,
                    AtmospherePollutionTiers = new List<AtmospherePollutionTierDto>
                    {
                        new() { Level = 0, LevelName = "Low", ThresholdExact = 5000m },
                        new() { Level = 1, LevelName = "Medium", ThresholdExact = 10000m },
                        new() { Level = 2, LevelName = "High", ThresholdExact = 15000m }
                    }
                }
            };

            string econ = EnginePanelInspector.InspectPanel(view, "economy", null);
            string rulesPol = CurrentRulesPanel.Format(view, null, null, "pollution");
            string rulesSpeed = CurrentRulesPanel.Format(view, null, null, "speed_endgame");

            Assert(!econ.Contains("*Pollution Mechanics*", StringComparison.Ordinal) &&
                   econ.Contains("PollutionEndGameTrigger: disabled (Atmosphere/Territory tiers: active)", StringComparison.Ordinal) &&
                   econ.Contains("EndGamePollutionThreshold=30000 (inactive)", StringComparison.Ordinal),
                $"Economy panel must drop static 670-char essay and clarify inactive EndGamePollutionThreshold:\n{econ}");
            Assert(rulesPol.Contains("PollutionEndGameTrigger: disabled (Atmosphere/Territory tiers: active)", StringComparison.Ordinal) &&
                   rulesPol.Contains("EndGamePollutionThreshold=30000 (inactive)", StringComparison.Ordinal) &&
                   rulesPol.Contains("NextThreshold=MaxTierReached | TurnsToNext=none", StringComparison.Ordinal),
                $"rules/pollution must clarify EndGame disabled + inactive threshold + MaxTierReached:\n{rulesPol}");
            Assert(rulesSpeed.Contains("TurnLimit: none (TurnLimit condition disabled)", StringComparison.Ordinal) &&
                   !rulesSpeed.Contains("TurnLimit: unknown", StringComparison.Ordinal),
                $"rules/speed_endgame (view-only) must report 'none (TurnLimit condition disabled)' for LastHumanStanding:\n{rulesSpeed}");

            // Unobserved conditions must still stay TurnLimit: unknown.
            view.Meta.EndGame.Conditions.Clear();
            string rulesSpeedUnknown = CurrentRulesPanel.Format(view, null, null, "speed_endgame");
            Assert(rulesSpeedUnknown.Contains("TurnLimit: unknown", StringComparison.Ordinal),
                $"Unobserved EndGame conditions must remain TurnLimit: unknown:\n{rulesSpeedUnknown}");
        });

        run("R26-C-P1-A7: Completed SatelliteLaunch NationalProject family renders Status=COMPLETE instead of Placed=False + 0/3 unlocked & unforbidden", () =>
        {
            var view = BuildLive0620View(seat: 1, turn: 356, era: 6);
            int compTile = 33 * 76 + 37;
            view.Map.ExploredHexTiles.Add(new() { TileIndex = compTile, Column = 37, Row = 33, VisibilityState = "LiveVisible" });
            view.WondersAndProjects.NationalProjects.Add(new NationalProjectDto
            {
                Guid = 33292UL, Family = "NationalProjectFamily_SatelliteLaunch", EmpireIndex = 1,
                Level = 3, IterationCount = 3, IsPlacedOnTerrain = false, ExclusionRadius = 1,
                LastCompletionTileIndex = compTile, IsOwnEmpire = true
            });
            for (int lv = 1; lv <= 3; lv++)
            {
                view.WondersAndProjects.NationalProjectDefinitions.Add(new NationalProjectDefinitionDto
                {
                    ViewerEmpireIndex = 1, Family = "NationalProjectFamily_SatelliteLaunch",
                    DefinitionName = $"Extension_NationalProject_SatelliteLaunch_Level{lv}",
                    NationalProjectLevel = lv, IsUnlocked = true, IsForbidden = true, LockOnCompletion = true,
                    HasNextProject = lv < 3,
                    NextProjectDefinitionName = lv < 3 ? $"Extension_NationalProject_SatelliteLaunch_Level{lv + 1}" : null
                });
            }

            string wonders = EnginePanelInspector.InspectPanel(view, "wonders", null);
            string prompt = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"))).PromptMarkdown;
            string familyCard = EnginePanelInspector.InspectNationalProjectFamily(view, new DefinitionInspectionRequestDto
            {
                DefinitionType = "constructible", DefinitionName = "NationalProjectFamily_SatelliteLaunch"
            }) ?? string.Empty;

            const string expectedComplete = "Status=COMPLETE (3/3 stages completed; last completion at (37,33); no remaining stages)";
            foreach (var (name, txt) in new[] { ("wonders", wonders), ("prompt", prompt), ("familyCard", familyCard) })
            {
                Assert(txt.Contains(expectedComplete, StringComparison.Ordinal) &&
                       !txt.Contains("Placed=`False`", StringComparison.Ordinal) &&
                       !txt.Contains("0/3` unlocked & unforbidden", StringComparison.Ordinal),
                    $"{name} must frame completed SatelliteLaunch cleanly:\n{txt}");
            }
        });

        run("R26-C-P1-Manuals & Hygiene: Manuals 06/03/02 sync, stale v0.5.7/v0.5.8 prose removed, zero LegacyMercuryDb on 0.6.20, <=970 line caps & zero secrets", () =>
        {
            string root = FindRepoRoot();
            string m02 = File.ReadAllText(Path.Combine(root, "manuals", "02_settlements_districts_and_economy.md"));
            string m03 = File.ReadAllText(Path.Combine(root, "manuals", "03_military_movement_and_combat_commander.md"));
            string m06 = File.ReadAllText(Path.Combine(root, "manuals", "06_action_tools_and_protocol_reference.md"));

            Assert(!m06.Contains("`armies`", StringComparison.Ordinal) &&
                   !m06.Contains("`battles`", StringComparison.Ordinal) &&
                   !m06.Contains("`army:<id>`", StringComparison.Ordinal),
                "manuals/06 must remove invalid military targetIds (armies, battles, army:<id>).");
            foreach (string required in new[]
                     {
                         "`<armyId>`", "`nuclear:<squadronId>[:x,y]`", "`army_actions:<armyId>`",
                         "`actions:army:<id>`", "`actions:squadron:<id>`", "`ransack`", "`range:<armyId>:<maxTurns>`",
                         "`army_cursor_order`", "op=\"leave_shared\"", "`army_upkeep`", "`squadronId`", "`awake_state`", "`continue_routes`"
                     })
            {
                Assert(m06.Contains(required, StringComparison.Ordinal), $"manuals/06 missing required selector/tool token: {required}");
            }
            foreach (string required in new[] { "`army_cursor_order`", "`squadronId`", "op=\"awake_state\"", "op=\"continue_routes\"" })
                Assert(m03.Contains(required, StringComparison.Ordinal), $"manuals/03 missing required military tool token: {required}");
            Assert(m02.Contains("op=\"leave_shared\"", StringComparison.Ordinal) && m02.Length > 16_000,
                "manuals/02 must document city_queue(op=\"leave_shared\") and stay > 16,000 chars.");

            foreach (string md in Directory.GetFiles(Path.Combine(root, "manuals"), "*.md"))
            {
                int maxLine = File.ReadAllLines(md).Max(l => l.Length);
                Assert(maxLine <= 900, $"{Path.GetFileName(md)} exceeded 900 chars/line (max={maxLine}).");
            }

            string settlementPromptSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Prompts", "Sections", "SettlementPromptSection.cs"));
            Assert(!settlementPromptSrc.Contains("v0.5.7", StringComparison.Ordinal) &&
                   !settlementPromptSrc.Contains("v0.5.8", StringComparison.Ordinal),
                "SettlementPromptSection.cs must not contain stale Bridge v0.5.7/v0.5.8 prose.");

            string[] modifiedCliHost =
            {
                "src/HumankindArena.CliHost/Panels/AirProduction.cs",
                "src/HumankindArena.CliHost/Panels/PanelInspectorCore.cs",
                "src/HumankindArena.CliHost/Panels/FormationCareLabels.cs",
                "src/HumankindArena.CliHost/Panels/MilitaryRosterDetail.cs",
                "src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.cs",
                "src/HumankindArena.CliHost/Panels/WondersAndDeedsPanels.cs",
                "src/HumankindArena.CliHost/Panels/WonderClaimCard.cs",
                "src/HumankindArena.CliHost/Panels/BattlePositionAndTelemetry.cs",
                "src/HumankindArena.CliHost/Panels/FieldOperationsPanel.cs",
                "src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs",
                "src/HumankindArena.CliHost/Panels/CurrentRulesPanel.cs",
                "src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs",
                "src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs",
                "src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.Pollution.cs",
                "src/HumankindArena.CliHost/Panels/NationalProjects.cs",
                "src/HumankindArena.CliHost/CultureCardText.cs",
                "src/HumankindArena.CliHost/Prompts/Sections/CoreAndEconomyPromptSection.cs",
                "src/HumankindArena.CliHost/Prompts/Sections/SocietyAndWondersPromptSection.cs",
                "src/HumankindArena.CliHost/Prompts/Sections/SettlementPromptSection.cs"
            };
            var secretRegex = new Regex(@"\bsk-[A-Za-z0-9_-]{8,}", RegexOptions.CultureInvariant);
            foreach (string rel in modifiedCliHost)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                int lines = File.ReadAllLines(full).Length;
                Assert(lines <= 970, $"{rel} exceeded strict 970-line cap ({lines} > 970).");
                Assert(!secretRegex.IsMatch(File.ReadAllText(full)), $"{rel} contains forbidden sk- secret token.");
            }
            int v065Lines = File.ReadAllLines(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "V065FollowupRenderFacts.cs")).Length;
            Assert(v065Lines <= 975, $"V065FollowupRenderFacts.cs must stay untouched <= 975 lines (got {v065Lines}).");
        });
    }
}
