using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 27 Track 2 (CliHost DeepSeek R26 UX Friction Fixes, Hardcoding Purge &amp; Manuals Sync)
/// deterministic offline verification suite:
/// - T2-P0-1: Expansionist Era Star below high-water peak unified `[need +4 live City terrs to reach 6]` in L2 Overview;
/// - T2-P0-2: Army 3753 `HealResourcesMet(Strategic)=False` &amp; `Blocked: Missing required resources (strategic resource prereq); PositionNotValid, LockedByBattle`;
/// - T2-P0-3: Purged hardcoded `CurrentEraIndex >= 6` in `HasNuclearStrikeRelevance` and gated all `LegacyMercuryDb` fallbacks on live `0.6.20`;
/// - T2-P1-1: Clean `NarrativeEffects` (`Social -1`, `Status: Conservative (Status_City_Conservative13)`, TextTables-only, zero `LegacyMercuryDb`);
/// - T2-P1-2: Unified Era-Star orientation naming (`Militarist`/`Aesthete`) &amp; final-era `no next-era star requirement (final era reached; era stars still grant Fame)`;
/// - T2-P1-3: Replaced `"claimed/built"` with `"already claimed (Claimed, InConstruction, or Built)"` for Taj Mahal / Eiffel Tower parity;
/// - T2-P1-4: `TotalAirUnits=... (Patrolling=..., NonPatrolling=...)` across L2.9 / military / air + `Unlocked facilities` clear zero-site labeling;
/// - T2-P1-5: Clean `Invalid` retreat flags, `OwnRoundActions=none (0x0)`, `ack=n/a (non-Result phase)`, `HealMasks=none (0x0)`, besieged queue quote, `BattleRole=Reinforcement`, and `(live bridge)` on `army_actions`;
/// - T2-P1-6: Pollution `[CURRENT / MAX TIER REACHED]` + `already above L{max} threshold`, expired `TimeoutEndTurn<=Turn`, and reloaded `WarAllOutWarStarted` unreported-turn notice;
/// - T2-P2-1 &amp; T2-P2-2: Static prose compaction, manuals `00`/`06` sync (`<= 807` chars/line), CliHost line caps (`<= 970`), zero `LegacyMercuryDb` on live `0.6.20`, and zero secret tokens.
/// </summary>
public static class Round27CliHostDeepSeekUxAndHygiene20Tests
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
                BridgeVersion = "0.6.20", GameId = "r27_live_test", LoadId = "r27_load_1",
                EmpireIndex = seat, EmpireName = "Mississippians", Turn = turn, SandboxFrame = 9400,
                WorldWidth = 76, WorldHeight = 43, WorldWrap = true, NumberOfMajorEmpires = 4,
                IsAlive = true, OwnFame = 8200f, OwnFameExact = 8200m, OwnFameRank = 0,
                FameLeaderboardEnabled = true, GameSpeedMultiplier = 1f,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Mississippians", CurrentFactionName = "Civilization_Era6_Americans", Fame = 8200f, FameExact = 8200m, EraIndex = era, Rank = 0, IsSelf = seat == 0, IsAlive = true },
                    new() { EmpireIndex = 1, EmpireName = "Swedes", CurrentFactionName = "Civilization_Era6_Swedes", Fame = 7900f, FameExact = 7900m, EraIndex = era, Rank = 1, IsSelf = seat == 1, IsAlive = true },
                    new() { EmpireIndex = 2, EmpireName = "Persians", CurrentFactionName = "Civilization_Era6_Soviets", Fame = 7500f, FameExact = 7500m, EraIndex = era, Rank = 2, IsSelf = seat == 2, IsAlive = true }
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
        Console.WriteLine("=== RUNNING ROUND 27 TRACK 2 (CLIHOST DEEPSEEK UX & HYGIENE) TESTS ===");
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
        Console.WriteLine($"=== ROUND 27 TRACK 2 SUMMARY: {passed} PASSED, {failures.Count} FAILED ===");
        return failures.Count == 0 ? 0 : 1;
    }

    public static void Run(Action<string, Action> run)
    {
        run("R27-T2-P0-1: Expansionist Era Star below high-water peak unifies live City territory delta in L2 Overview and Cultures panel", () =>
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

            var manuals = new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"));
            string prompt = TurnPromptAssembler.Assemble(view, manuals).PromptMarkdown;
            string cultures = EnginePanelInspector.InspectPanel(view, "cultures", "stars");

            Assert(prompt.Contains("[need +4 live City terrs to reach 6]", StringComparison.Ordinal) &&
                   !prompt.Contains("[need `+1`]", StringComparison.Ordinal) &&
                   prompt.Contains("[need `+3`]", StringComparison.Ordinal) &&
                   cultures.Contains("need +4 live City territories to reach 6 for L2", StringComparison.Ordinal),
                $"L2 Overview must match Cultures panel (+4 live City terrs, not +1):\nPROMPT:\n{prompt}\nCULTURES:\n{cultures}");
        });

        run("R27-T2-P0-2: Army 3753 separates strategic resource prereq from treasury Money and PositionNotValid/LockedByBattle locks", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 165, era: 3);
            var unit = new UnitCompleteState
            {
                UnitGuid = 9001UL, DefinitionName = "LandUnit_Era3_Common_Knights", LocalizedName = "Knights",
                HealthRatio = 0.65f, MovementRatio = 1f, LandSpeed = 4f, CombatStrengthExact = 35m,
                CanHealNow = false, HealResourcesMet = false, HealCostKnown = true, HealCostExact = 45m,
                HealFailureFlags = "PositionNotValid",
                HasUpgrade = true, UpgradeDefinitionName = "LandUnit_Era4_Common_Dragoons",
                CanUpgradeNow = false, UpgradeResourcesMet = false, UpgradeCostExact = 120m,
                HealMasks = new List<EngineFlags>
                {
                    new() { EnumType = "HealMask", MaskHex = "0x0", Names = Array.Empty<string>() },
                    new() { EnumType = "HealMask2", MaskHex = "0x0", Names = Array.Empty<string>() }
                }
            };
            var army3753 = new ArmyCompleteState
            {
                ArmyGuid = 3753UL, OwnerEmpireIndex = 0, Column = 20, Row = 14, TileIndex = 14 * 76 + 20, TerritoryIndex = 9,
                State = "Idle", MovementSpeed = 4f, CombatStrengthExact = 35m, UpkeepExact = 10m, IsLocked = true,
                HealFailureFlags = "PositionNotValid", HealCostKnown = true, HealCostExact = 45m,
                OwnCondition = new OwnArmyConditionDto
                {
                    OwnRosterVerified = true, InHealingArea = false, IsLockedByBattle = true,
                    HealQuote = new FormationCareQuote
                    {
                        MoneyExact = 45m, EnoughMoney = true, EnoughStrategicForOne = false,
                        ResourceEligibleUnitIds = Array.Empty<ulong>()
                    }
                },
                Units = new List<UnitCompleteState> { unit }
            };
            view.Military.OwnArmies.Add(army3753);

            string statusWithReason = EnginePanelInspector.FormatUnitCareStatusWithReason(army3753, unit, upgrade: false);
            Assert(statusWithReason == "Blocked: Missing required resources (strategic resource prereq); PositionNotValid, LockedByBattle",
                $"Expected clean separation of strategic resource prereq and PositionNotValid/LockedByBattle, got: {statusWithReason}");

            string unitDetail = EnginePanelInspector.InspectPanel(view, "military", "unit:9001");
            Assert(unitDetail.Contains("HealResourcesMet(Strategic)=False", StringComparison.Ordinal) &&
                   unitDetail.Contains("UpgradeResourcesMet(Strategic)=False", StringComparison.Ordinal) &&
                   unitDetail.Contains("HealMasks=none (0x0)", StringComparison.Ordinal) &&
                   !unitDetail.Contains("0x0  / 0x0", StringComparison.Ordinal),
                $"Unit detail must clarify Strategic prereq and clean HealMasks:\n{unitDetail}");

            // UnitCareStatus alone with no extra flags
            unit.HealFailureFlags = "None";
            string statusAlone = EnginePanelInspector.UnitCareStatus(unit, upgrade: false);
            Assert(statusAlone == "Missing required resources (strategic resource prereq)",
                $"UnitCareStatus without flags mismatch: {statusAlone}");
        });

        run("R27-T2-P0-3: HasNuclearStrikeRelevance removes hardcoded Era>=6 and live 0.6.20 gates all LegacyMercuryDb fallbacks", () =>
        {
            OfficialEnglishLocalization.ResetLegacyMercuryDbForTest();
            long beforeLegacy = OfficialEnglishLocalization.LegacyMercuryDbAccessCount;

            // (a) Era 6 view WITHOUT any nuclear squadrons/silos/strikes/abilities/projects/techs must NOT surface CanLaunchNuclearStrike
            var era6NoNuke = BuildLive0620View(seat: 0, turn: 356, era: 6);
            era6NoNuke.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1, OtherEmpireName = "Swedes", OtherIsAlive = true, IsFullyKnown = true,
                DiplomaticState = "War", IsAtWar = true, CanLaunchNuclearStrike = true
            });
            string preWarNoNuke = EnginePanelInspector.FormatPreWarImpactLine(era6NoNuke, era6NoNuke.Diplomacy.MajorRelations[0]);
            Assert(!preWarNoNuke.Contains("CanLaunchNuclearStrike", StringComparison.Ordinal),
                $"Era 6 without live nuclear capability/tech must NOT emit CanLaunchNuclearStrike:\n{preWarNoNuke}");

            // Adding a live missile silo (even in Era 4 custom timeline!) surfaces CanLaunchNuclearStrike
            era6NoNuke.EraAndCulture.CurrentEraIndex = 4;
            era6NoNuke.Military.MissileSiloTileIndices.Add(10 * 76 + 10);
            string preWarWithSilo = EnginePanelInspector.FormatPreWarImpactLine(era6NoNuke, era6NoNuke.Diplomacy.MajorRelations[0]);
            Assert(preWarWithSilo.Contains("CanLaunchNuclearStrike=`True`", StringComparison.Ordinal),
                $"Live missile silo must surface CanLaunchNuclearStrike regardless of Era index:\n{preWarWithSilo}");

            // (b) Live 0.6.20 resource luxury/wondrous & tooltip helpers with empty EffectLines must NEVER touch LegacyMercuryDb
            era6NoNuke.Economy.Resources.Add(new EmpireResourceStateDto
            {
                Name = "Luxury01", MapResourceName = "Resource_Luxury01", LocalizedName = "Silk",
                IsStrategic = false, HasAppeared = true, IsDiscovered = true, TotalAccessCount = 2f,
                WondrousDefinitionName = "Extension_Wondrous_Luxury01",
                EffectLines = new List<string>(), WondrousEffectLines = new List<string>()
            });
            era6NoNuke.Diplomacy.MajorRelations[0].ExternalTrade = new TradePartnerStateDto
            {
                RoadStatus = "Active",
                Offers = new List<TradedResourceOfferDto>
                {
                    new() { ResourceName = "Luxury01", ResourceType = "Resource_Luxury01", LocalizedName = "Silk", IsStrategic = false, AvailableCount = 2, AffordableCount = 2 }
                }
            };
            _ = EnginePanelInspector.InspectPanel(era6NoNuke, "economy", null);
            _ = EnginePanelInspector.InspectPanel(era6NoNuke, "diplomacy", "1");
            _ = EnginePanelInspector.ResolveCompactLuxuryEffect(era6NoNuke.Economy.Resources[0], bridgePopulatedAny: false, allowLegacyDb: false);
            _ = EnginePanelInspector.ResolveCleanWondrousEffect(era6NoNuke.Economy.Resources[0], "Extension_Wondrous_Luxury01", bridgePopulatedAny: false, allowLegacyDb: false);
            _ = HumanTooltipCalculator.InferInfrastructureEffectHint("Infrastructure_Food_Family01_01", "Infrastructure", allowLegacyDb: false);

            Assert(!OfficialEnglishLocalization.IsLegacyMercuryDbLoaded &&
                   OfficialEnglishLocalization.LegacyMercuryDbAccessCount == beforeLegacy,
                $"Live 0.6.20 panels and gated helpers must NEVER load LegacyMercuryDbTables (accesses={OfficialEnglishLocalization.LegacyMercuryDbAccessCount - beforeLegacy}).");

            string warVassalSrc = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "HumankindArena.CliHost", "Panels", "WarAndVassalPanels.cs"));
            Assert(!warVassalSrc.Contains("CurrentEraIndex >= 6", StringComparison.Ordinal),
                "WarAndVassalPanels.cs must not contain hardcoded CurrentEraIndex >= 6.");
        });

        run("R27-T2-P1-1: NarrativeEffects omits redundant :IdeologicalAxis_* and humanizes Status/Descriptor via TextTables only", () =>
        {
            OfficialEnglishLocalization.ResetLegacyMercuryDbForTest();
            long beforeLegacy = OfficialEnglishLocalization.LegacyMercuryDbAccessCount;

            var choice = new NarrativeChoiceDto
            {
                ChoiceIndex = 0, Title = "Tradition", IsAvailable = true,
                Effects = new List<NarrativeEffectDto>
                {
                    new() { Kind = "SimulationEventEffect_ModifyIdeologicalAxis", LocalizedAxis = "Social", DefinitionNames = new List<string> { "IdeologicalAxis_Social" }, Amount = -1m },
                    new() { Kind = "SimulationEventEffect_ApplyStatus", DefinitionNames = new List<string> { "Status_City_Conservative13" }, EffectiveDurationTurns = 10, DurationIsPermanent = false },
                    new() { Kind = "SimulationEventEffect_ApplyDescriptor", DefinitionNames = new List<string> { "Descriptor_Scholarly" } }
                }
            };

            var lines = NarrativeEffects.Lines(choice, live: true);
            Assert(lines.Count == 3, $"Expected 3 lines, got {lines.Count}");
            Assert(lines[0] == "Social -1", $"Expected clean 'Social -1' without redundant :IdeologicalAxis_Social, got: {lines[0]}");
            Assert(lines[1].Contains("Status: Conservative (Status_City_Conservative13)", StringComparison.Ordinal) &&
                   lines[1].Contains("[duration=10 turns]", StringComparison.Ordinal) &&
                   !lines[1].Contains("Status:Status_City_Conservative13", StringComparison.Ordinal),
                $"Status effect must humanize cleanly: {lines[1]}");
            Assert(lines[2].Contains("Descriptor: Scholarly (Descriptor_Scholarly)", StringComparison.Ordinal),
                $"Descriptor effect must humanize cleanly: {lines[2]}");
            Assert(!OfficialEnglishLocalization.IsLegacyMercuryDbLoaded &&
                   OfficialEnglishLocalization.LegacyMercuryDbAccessCount == beforeLegacy,
                "NarrativeEffects formatting must use TextTables only and NEVER load LegacyMercuryDb.");
        });

        run("R27-T2-P1-2: CurrentRulesPanel unifies Militarist/Aesthete naming and replaces final-era required 0", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 356, era: 6);
            view.Meta.EndGameEraLimit = 6;
            view.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new() { DefinitionName = "Fame_EraStar_Warmonger", Orientation = "Warmonger", LocalizedOrientation = "Militarist", UnlockedLevel = 2, MaxLevel = 3, CurrentScoreExact = 18m, NextThresholdExact = 24m, FameRewardExact = 300m, FameRewardKnown = true },
                new() { DefinitionName = "Fame_EraStar_Cultural", Orientation = "Cultural", LocalizedOrientation = "Aesthete", UnlockedLevel = 3, MaxLevel = 3, CurrentScoreExact = 50000m, NextThresholdExact = 45000m, FameRewardExact = 0m, FameRewardKnown = true }
            };
            var rules = new MatchRulesSnapshotDto
            {
                GameId = view.Meta.GameId,
                TimelineAndEras = new TimelineAndErasRulesDto
                {
                    TimelineDefinitionName = "Timeline_Default", StartingEraIndex = 0, EndingEraIndex = 6, GlobalEraIndex = 6,
                    EraStars = new List<EraStarRuleDto>
                    {
                        new() { DefinitionName = "Fame_EraStar_Warmonger", GameplayOrientation = "Warmonger", EnableGameplayOrientationBonus = true, GameplayOrientationFactor = 1.5f, MaxFameRewardExact = 300m, LevelsCount = 3 },
                        new() { DefinitionName = "Fame_EraStar_Cultural", GameplayOrientation = "Cultural", EnableGameplayOrientationBonus = true, GameplayOrientationFactor = 1.5f, MaxFameRewardExact = 300m, LevelsCount = 3 }
                    }
                }
            };

            string summary = CurrentRulesPanel.Format(view, rules, null, "summary");
            string erasViewOnly = CurrentRulesPanel.Format(view, null, null, "eras_stars");
            string erasLive = CurrentRulesPanel.Format(view, rules, null, "eras_stars");

            foreach (var (lbl, text) in new[] { ("summary", summary), ("eras_view", erasViewOnly), ("eras_live", erasLive) })
            {
                Assert(text.Contains("no next-era star requirement (final era reached; era stars still grant Fame)", StringComparison.Ordinal) &&
                       !text.Contains("required 0", StringComparison.Ordinal),
                    $"{lbl} on 0.6.20 must replace 'required 0' at final era:\n{text}");
                Assert(text.Contains("Militarist", StringComparison.Ordinal) &&
                       text.Contains("Aesthete", StringComparison.Ordinal),
                    $"{lbl} must display Militarist and Aesthete localized orientations:\n{text}");
            }
            Assert(!summary.Contains("- Warmonger", StringComparison.Ordinal) && !summary.Contains("- Cultural", StringComparison.Ordinal) &&
                   !erasViewOnly.Contains("- Warmonger", StringComparison.Ordinal) && !erasViewOnly.Contains("- Cultural", StringComparison.Ordinal) &&
                   !erasLive.Contains("(Warmonger)", StringComparison.Ordinal) && !erasLive.Contains("(Cultural)", StringComparison.Ordinal),
                $"CurrentRulesPanel must not fall back to raw Warmonger/Cultural when LocalizedOrientation is present:\n{summary}\n---\n{erasLive}");
        });

        run("R27-T2-P1-3: Wonders panel and L2.8 prompt replace claimed/built contradiction with already claimed (Claimed, InConstruction, or Built)", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 320, era: 5);
            view.Meta.BridgeVersion = "0.6.16"; // exercises non-native-claim summary path in both panel & L2.8
            view.WondersAndProjects.WonderClaimInfluenceThreshold = 2000f;
            view.WondersAndProjects.ClaimInfluenceExact = 2000m;
            view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era4_TajMahal", LocalizedName = "Taj Mahal",
                EraIndex = 4, Status = "Claimed", IsBuilt = false, IsInConstruction = false,
                ClaimedByEmpireIndex = 2, ClaimerEmpireIndex = 2, CanClaimNow = false
            });
            view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era5_EiffelTower", LocalizedName = "Eiffel Tower",
                EraIndex = 5, Status = "InConstruction", IsBuilt = false, IsInConstruction = true,
                ClaimedByEmpireIndex = 1, ClaimerEmpireIndex = 1, CanClaimNow = false
            });

            string wondersPanel = EnginePanelInspector.InspectPanel(view, "wonders", null);
            string prompt = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"))).PromptMarkdown;
            Assert(wondersPanel.Contains("already claimed (Claimed, InConstruction, or Built)", StringComparison.Ordinal) &&
                   !wondersPanel.Contains("claimed/built", StringComparison.Ordinal) &&
                   prompt.Contains("already claimed (Claimed, InConstruction, or Built)", StringComparison.Ordinal) &&
                   !prompt.Contains("claimed/built", StringComparison.Ordinal),
                $"Wonders panel and L2.8 must replace 'claimed/built' with 'already claimed (Claimed, InConstruction, or Built)':\n{wondersPanel}");

            // Also verify AllArtificialWondersAlreadyClaimed banner on live 0.6.20
            view.Meta.BridgeVersion = "0.6.20";
            view.WondersAndProjects.ClaimAnyWonderFailures = "AllArtificialWondersAlreadyClaimed";
            string allClaimed = EnginePanelInspector.InspectPanel(view, "wonders", null);
            Assert(allClaimed.Contains("already claimed (Claimed, InConstruction, or Built)", StringComparison.Ordinal) &&
                   !allClaimed.Contains("claimed/built", StringComparison.Ordinal),
                $"All-claimed banner must not say claimed/built:\n{allClaimed}");
        });

        run("R27-T2-P1-4: Air squadrons/airframes/patrolling breakdown across L2.9, military, and air panels + Unlocked facilities zero-site labels", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 320, era: 6);
            int airTile = 10 * 76 + 10;
            int siloTile = 12 * 76 + 15;
            view.Military.AirportTileIndices.Add(airTile);
            view.Military.MissileSiloTileIndices.Add(siloTile);
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 43601UL, OwnerEmpireIndex = 0, Column = 10, Row = 10, TileIndex = airTile,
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
                SquadronGuid = 43602UL, OwnerEmpireIndex = 0, Column = 15, Row = 12, TileIndex = siloTile,
                SquadronState = "Idle", UnitCount = 3, OwnRosterVerified = true, IsLockedByBattle = false, IsLockedByAirStrike = false,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 201UL, DefinitionName = "AirUnit_Era6_Common_CruiseMissile", LocalizedName = "Cruise Missile", OwnAbilityTags = new() { "MissileStrike" }, HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = false },
                    new() { UnitGuid = 202UL, DefinitionName = "AirUnit_Era6_Common_CruiseMissile", LocalizedName = "Cruise Missile", OwnAbilityTags = new() { "MissileStrike" }, HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = false },
                    new() { UnitGuid = 203UL, DefinitionName = "AirUnit_Era6_Common_CruiseMissile", LocalizedName = "Cruise Missile", OwnAbilityTags = new() { "MissileStrike" }, HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = false }
                }
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 901UL, Name = "Alpha", Status = "City", MainTerritoryIndex = 1,
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new() { DefinitionName = "Extension_Base_MissileSilo", Category = "Missile", IsPositionable = true, IsAvailable = true, ValidPlacementTilesTotalCount = 0, ValidPlacementTilesTruncated = false, ProductionCostExact = 1100m }
                }
            });

            string prompt = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"))).PromptMarkdown;
            string mil = EnginePanelInspector.InspectPanel(view, "military", null);
            string airSingle = EnginePanelInspector.InspectPanel(view, "military", "air");

            Assert(prompt.Contains("OwnSquadrons=`2`, TotalAirUnits=7 (Patrolling=2, NonPatrolling=5, MissileSquadrons=1)", StringComparison.Ordinal) &&
                   mil.Contains("OwnSquadrons=`2`, TotalAirUnits=`7` (Patrolling=`2`, NonPatrolling=`5`, MissileSquadrons=1)", StringComparison.Ordinal) &&
                   airSingle.Contains("OwnSquadrons=2, TotalAirUnits=7 (Patrolling=2, NonPatrolling=5, MissileSquadrons=1)", StringComparison.Ordinal),
                $"All three air summaries must show TotalAirUnits/Patrolling/NonPatrolling/MissileSquadrons:\nMIL:\n{mil}\nAIR:\n{airSingle}");
            Assert(airSingle.Contains("Unlocked facility (not tech-locked), no confirmed build site (0 buildable placement tiles in this city right now)", StringComparison.Ordinal),
                $"Single-city air panel must label Unlocked facility with 0 buildable placement tiles:\n{airSingle}");

            for (int c = 2; c <= 4; c++)
            {
                view.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = (ulong)(900 + c), Name = $"City{c}", Status = "City", MainTerritoryIndex = c,
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new() { DefinitionName = "Extension_Base_MissileSilo", Category = "Missile", IsPositionable = true, IsAvailable = true, ValidPlacementTilesTotalCount = 0, ValidPlacementTilesTruncated = false, ProductionCostExact = 1100m }
                    }
                });
            }
            string airMulti = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(airMulti.Contains("Unlocked facilities — 0 valid placement tiles for new/additional build in this city: Extension_Base_MissileSilo", StringComparison.Ordinal),
                $"Multi-city air panel must clearly label 'Unlocked facilities — 0 valid placement tiles for new/additional build in this city:':\n{airMulti}");
        });

        run("R27-T2-P1-5: Clean Invalid retreat flags, OwnRoundActions=none (0x0), ack=n/a, besieged queue quote, BattleRole=Reinforcement & live bridge hint", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 240, era: 4);
            var battle = new BattleCompleteState
            {
                BattleGuid = 5501UL, ViewerBattleSlot = 0, BattleType = "Field", BattleState = "ContenderRound",
                IsFinished = false, CurrentRound = 1, MaximumRoundCount = 3,
                BattleColumn = 18, BattleRow = 12, BattleTileIndex = 12 * 76 + 18,
                AttackerEmpireIndex = 0, DefenderEmpireIndex = 1, EmpirePlayingIndex = 0,
                AttackerRetreatFailures = "Invalid", DefenderRetreatFailures = "None",
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0, ViewerRole = "Attacker", OwnGroupRole = "Attacker",
                    BattleState = "ContenderRound", CurrentTurn = 240,
                    PlayerControlEnabled = true, ForceAIControl = false, OwnContenderVerified = true,
                    CanConfirmNow = true, CanRequestInstantResolveNow = false, CanAcknowledgeResultNow = null
                },
                Report = new BattleReportDto
                {
                    Available = true, RoundCount = 1,
                    Units = new List<BattleReportUnitDto>
                    {
                        new()
                        {
                            EmpireIndex = 0, BattleUnitGuid = 7701UL, DefinitionName = "LandUnit_Era4_Common_Musketeers",
                            LocalizedName = "Musketeers", BattleUnitState = "Deployed", HealthRatio = 1f, HealthMax = 100f,
                            IsVisibleToViewer = true, IsDead = false, IsUndeployed = false,
                            ViewerTurn = new BattleViewerUnitTurnDto
                            {
                                IsTurnFinished = false, IsDeployedAndIdle = true, MovementRatio = 1f,
                                OwnRoundActions = new EngineFlags { EnumType = "BattleUnitAction", MaskHex = "0x0", Names = Array.Empty<string>() }
                            }
                        }
                    }
                }
            };
            view.Military.ActiveBattles.Add(battle);

            var reinforceArmy = new ArmyCompleteState
            {
                ArmyGuid = 6601UL, OwnerEmpireIndex = 0, Column = 16, Row = 11, TileIndex = 11 * 76 + 16, TerritoryIndex = 4,
                ViewerBattleSlot = 0, State = "Idle", IsLocked = true, MovementSpeed = 4f, CombatStrengthExact = 80m,
                OwnCondition = new OwnArmyConditionDto { OwnRosterVerified = true, IsLockedByBattle = true, BattleRole = "Reinforcement" },
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 7702UL, DefinitionName = "LandUnit_Era4_Common_Musketeers", LocalizedName = "Musketeers", HealthRatio = 1f, MovementRatio = 1f, LandSpeed = 4f }
                }
            };
            view.Military.OwnArmies.Add(reinforceArmy);

            string milOverview = EnginePanelInspector.InspectPanel(view, "military", null);
            string armyDetail = EnginePanelInspector.InspectPanel(view, "military", "6601");
            string battlePanel = EnginePanelInspector.InspectPanel(view, "military", "battle:5501");
            var mand = MandatoryDecisionService.EvaluateAll(view).FirstOrDefault(x => x.Category == "ActiveBattle");

            Assert(milOverview.Contains("YourRetreatFlags=`Invalid` (retreat not permitted in current battle state/role)", StringComparison.Ordinal) &&
                   mand != null && mand.ShortPromptLine.Contains("RetreatLocked=`Invalid` (retreat not permitted in current battle state/role)", StringComparison.Ordinal),
                $"Invalid retreat flag must be clarified in both military panel and MandatoryDecisionService:\n{milOverview}\n{mand?.ShortPromptLine}");
            Assert(battlePanel.Contains("OwnRoundActions=none (0x0)", StringComparison.Ordinal) &&
                   !battlePanel.Contains("OwnRoundActions=0x0 []", StringComparison.Ordinal) &&
                   battlePanel.Contains("ack=n/a (non-Result phase)", StringComparison.Ordinal) &&
                   !battlePanel.Contains(" ack=unknown", StringComparison.Ordinal),
                $"BattleTurnPanel must render OwnRoundActions=none (0x0) and ack=n/a (non-Result phase):\n{battlePanel}");
            const string expectedReinforce = "BattleRole=Reinforcement (strategic map tile (16,11); deployed units appear on tactical hexes inside battleId=5501)";
            Assert(milOverview.Contains(expectedReinforce, StringComparison.Ordinal) &&
                   armyDetail.Contains(expectedReinforce, StringComparison.Ordinal) &&
                   milOverview.Contains("targetId=\"army_actions:<armyId>\" (live bridge)", StringComparison.Ordinal),
                $"Reinforcement strategic/tactical note and (live bridge) hint missing:\n{milOverview}\n---\n{armyDetail}");

            // ConstructionQueueTiming besieged city observation
            var city = new SettlementCompleteState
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
            var timing = ConstructionQueueTiming.For(city.ConstructionQueue[0], city, view);
            Assert(timing.Turns == null &&
                   timing.Observation.Contains("besieged — city production paused/uncertain while under siege; pre-siege UI quote=1t incl. reserve", StringComparison.Ordinal),
                $"Besieged queue head timing observation mismatch: {timing.Observation}");
        });

        run("R27-T2-P1-6: Pollution [CURRENT / MAX TIER REACHED], expired TimeoutEndTurn<=Turn, and reloaded WarAllOutWarStarted notice", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 356, era: 6);
            view.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 356, SandboxFrame = 9400,
                ClimateAndTimeline = new ClimateAndTimelineDto
                {
                    IsPollutionDisabled = false, HasWorldPollutionStarted = true,
                    AtmospherePollutionLevel = 1, AtmospherePollutionLevelName = "High Pollution",
                    AtmospherePollutionStatusName = "Climate_L1",
                    WorldAtmospherePollutionStockExact = 18500m, WorldAtmospherePollutionNetExact = 140m,
                    NextAtmospherePollutionThresholdExact = null, TurnsToNextAtmosphereThresholdExact = null,
                    AtmospherePollutionTiers = new List<AtmospherePollutionTierDto>
                    {
                        new() { Level = 0, LevelName = "Low", ThresholdExact = 5000m },
                        new() { Level = 1, LevelName = "High", ThresholdExact = 10000m }
                    }
                }
            };
            var rules = new MatchRulesSnapshotDto
            {
                GameId = view.Meta.GameId,
                PollutionAndClimate = new PollutionAndClimateRulesDto
                {
                    PollutionDefinitionName = "Pol_Std", IsPollutionDisabled = false, WorldSizeFactorExact = 1.5m, MajorEmpireCount = 4,
                    AtmosphereTiers = new List<PollutionTierRuleDto>
                    {
                        new() { LevelIndex = 0, BaseThresholdExact = 3333m, EffectiveThresholdExact = 5000m, StatusName = "Climate_L0" },
                        new() { LevelIndex = 1, BaseThresholdExact = 6667m, EffectiveThresholdExact = 10000m, StatusName = "Climate_L1" }
                    }
                }
            };

            string econ = EnginePanelInspector.InspectPanel(view, "economy", null);
            string rulesPolView = CurrentRulesPanel.Format(view, null, null, "pollution");
            string rulesPolLive = CurrentRulesPanel.Format(view, rules, null, "pollution");
            Assert(econ.Contains("[CURRENT / MAX TIER REACHED]", StringComparison.Ordinal) &&
                   econ.Contains("NextThreshold=MaxTierReached (none — already above L1 threshold)", StringComparison.Ordinal) &&
                   rulesPolView.Contains("[CURRENT / MAX TIER REACHED]", StringComparison.Ordinal) &&
                   rulesPolView.Contains("NextThreshold=MaxTierReached | TurnsToNext=none (already above L1 threshold)", StringComparison.Ordinal) &&
                   rulesPolLive.Contains("Level 1 [CURRENT / MAX TIER REACHED]", StringComparison.Ordinal),
                $"Pollution max tier tag / threshold explanation mismatch:\nECON:\n{econ}\nRULES_VIEW:\n{rulesPolView}\nRULES_LIVE:\n{rulesPolLive}");

            // TimeoutEndTurn <= Turn (expired) vs > Turn (active)
            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 356, SandboxFrame = 9400,
                DiplomaticExhaustionAndLogs = new List<BilateralWarExhaustionDto>
                {
                    new() { OtherEmpireIndex = 1, TimeoutEndTurn = 355, NumberOfTurnsBeforeCanProposeAgain = 0, WarScoreGlobalMultiplierExact = 1m },
                    new() { OtherEmpireIndex = 2, TimeoutEndTurn = 360, NumberOfTurnsBeforeCanProposeAgain = 4, WarScoreGlobalMultiplierExact = 1m }
                }
            };
            string inlineExpired = LateTelemetryInlineSummaries.FormatDiplomacyLateSummary(view, 1);
            string inlineActive = LateTelemetryInlineSummaries.FormatDiplomacyLateSummary(view, 2);
            var sbExh = new StringBuilder();
            LateWarTelemetryPanels.AppendDiplomaticExhaustionAndLogs(sbExh, view.LateWarTelemetry, 1);
            LateWarTelemetryPanels.AppendDiplomaticExhaustionAndLogs(sbExh, view.LateWarTelemetry, 2);
            string panelExh = sbExh.ToString();

            Assert(inlineExpired.Contains("TimeoutEndTurn=T355 (expired)", StringComparison.Ordinal) &&
                   inlineActive.Contains("TimeoutEndTurn=`360`", StringComparison.Ordinal) &&
                   !inlineActive.Contains("(expired)", StringComparison.Ordinal) &&
                   panelExh.Contains("TimeoutEndTurn=T355 (expired)", StringComparison.Ordinal) &&
                   panelExh.Contains("TimeoutEndTurn=`360`", StringComparison.Ordinal),
                $"Expired vs active TimeoutEndTurn mismatch:\n{inlineExpired}\n{inlineActive}\n{panelExh}");

            // Reloaded WarAllOutWarStarted with Turn == null && ObservedAtTurn == view.Meta.Turn
            view.EventsAndNotifications.NotificationCount = 2;
            view.EventsAndNotifications.NotificationsTruncated = false;
            view.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                new()
                {
                    NotificationId = 901, ViewerEmpireIndex = 0, Turn = null, ObservedAtTurn = 356, FirstSeenTurn = 356, IsNewThisTurn = true,
                    Category = "WarAllOutWarStarted", Priority = "High", Status = "Unread", PayloadComplete = true,
                    Fields = new() { ["OtherEmpireIndex"] = "1" }
                },
                new()
                {
                    NotificationId = 902, ViewerEmpireIndex = 0, Turn = 356, ObservedAtTurn = 356, FirstSeenTurn = 356, IsNewThisTurn = true,
                    Category = "WarDeclared", Priority = "High", Status = "Unread", PayloadComplete = true,
                    Fields = new() { ["OtherEmpireIndex"] = "2" }
                }
            };
            string notifPanel = EnginePanelInspector.InspectPanel(view, "notifications", null);
            string prompt = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"))).PromptMarkdown;
            const string expectedReloadNote = "(observed T356; native event turn unreported — may reflect prior/loaded state)";
            Assert(notifPanel.Contains(expectedReloadNote, StringComparison.Ordinal) &&
                   prompt.Contains(expectedReloadNote, StringComparison.Ordinal),
                $"Turnless reloaded WarAllOutWarStarted must clarify unreported native turn:\n{notifPanel}");
            string warDeclaredLine = notifPanel.Split('\n').First(l => l.Contains("WarDeclared", StringComparison.Ordinal));
            Assert(!warDeclaredLine.Contains("native event turn unreported", StringComparison.Ordinal),
                $"Notification with native Turn=356 must NOT emit unreported turn warning: {warDeclaredLine}");
        });

        run("R27-T2-P2-1 & P2-2 & Hygiene: Prose compaction, manuals 00/06 sync (<=807 chars/line), CliHost <=970 line caps & zero secrets", () =>
        {
            string root = FindRepoRoot();

            // Compact Settlement HUD legend preserves all mechanics tokens while staying concise
            string hudLegend = EnginePanelInspector.FormatSettlementHudLegendPanelHeader();
            Assert(hudLegend.Length < 750 &&
                   hudLegend.Contains("Settlement HUD Legend (full human-UI parity", StringComparison.Ordinal) &&
                   hudLegend.Contains("`read_manual(\"02\")` §7", StringComparison.Ordinal) &&
                   hudLegend.Contains("cap = total Workplace slots", StringComparison.Ordinal) &&
                   hudLegend.Contains("both `job` and `toJob` are required", StringComparison.Ordinal),
                $"Compacted Settlement HUD Legend failed budget or token parity (len={hudLegend.Length}):\n{hudLegend}");

            // Manuals 00 & 06 sync and strict <= 807 chars/line cap across all manuals
            string m00 = File.ReadAllText(Path.Combine(root, "manuals", "00_core_rules_charter.md"));
            string m06 = File.ReadAllText(Path.Combine(root, "manuals", "06_action_tools_and_protocol_reference.md"));
            Assert(m00.Contains("`read_manual(topic)` (`00`..`06`)", StringComparison.Ordinal) &&
                   !m00.Contains("`read_manual(topic)` (`01`..`06`)", StringComparison.Ordinal) &&
                   m00.Length is >= 14_960 and <= 15_580,
                $"manuals/00 must list `00`..`06` and stay in 14,960..15,580 chars (got {m00.Length}).");
            foreach (string required in new[]
                     {
                         "`army_actions:<armyId>` (live bridge)", ":exhaustion", ":grievances",
                         "`pings`", "`consulate`", "`congress`", "`army_cursor_preview`** (Zone B"
                     })
            {
                Assert(m06.Contains(required, StringComparison.Ordinal),
                    $"manuals/06 missing required R27 sync token: {required}");
            }

            foreach (string md in Directory.GetFiles(Path.Combine(root, "manuals"), "*.md"))
            {
                int maxLine = File.ReadAllLines(md).Max(l => l.Length);
                Assert(maxLine <= 807, $"{Path.GetFileName(md)} exceeded strict 807-char line cap (max={maxLine}).");
            }

            // Line caps <= 970 across all modified CliHost files (+ stricter legacy caps) & zero synthetic sk- secrets
            (string Rel, int MaxLines)[] modifiedCliHost =
            {
                ("src/HumankindArena.CliHost/Prompts/Sections/CoreAndEconomyPromptSection.cs", 970),
                ("src/HumankindArena.CliHost/Panels/UnitCarePanel.cs", 970),
                ("src/HumankindArena.CliHost/Panels/MilitaryRosterDetail.cs", 970),
                ("src/HumankindArena.CliHost/Panels/WarAndVassalPanels.cs", 970),
                ("src/HumankindArena.CliHost/Panels/DiplomacyPanel.Compact.cs", 970),
                ("src/HumankindArena.CliHost/Panels/ResourceReceipts.cs", 970),
                ("src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs", 970),
                ("src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.Pollution.cs", 970),
                ("src/HumankindArena.CliHost/HumanTooltipCalculator.cs", 970),
                ("src/HumankindArena.CliHost/NarrativeEffects.cs", 970),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.cs", 900),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs", 890),
                ("src/HumankindArena.CliHost/Panels/WondersAndDeedsPanels.cs", 970),
                ("src/HumankindArena.CliHost/Prompts/Sections/SocietyAndWondersPromptSection.cs", 970),
                ("src/HumankindArena.CliHost/Prompts/Sections/MilitaryAndDiplomacyPromptSection.cs", 970),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs", 970),
                ("src/HumankindArena.CliHost/Panels/FieldOperationsPanel.cs", 970),
                ("src/HumankindArena.CliHost/Panels/AirProduction.cs", 970),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.Squadron.cs", 970),
                ("src/HumankindArena.CliHost/MandatoryDecisionService.cs", 970),
                ("src/HumankindArena.CliHost/Panels/BattleTurnPanel.cs", 970),
                ("src/HumankindArena.CliHost/Panels/ConstructionQueueTiming.cs", 970),
                ("src/HumankindArena.CliHost/Panels/LateTelemetryInlineSummaries.cs", 970),
                ("src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.cs", 650),
                ("src/HumankindArena.CliHost/Panels/NotificationReadout.cs", 970),
                ("src/HumankindArena.CliHost/Prompts/TurnPromptAssembler.cs", 970),
                ("src/HumankindArena.CliHost/Panels/PanelInspectorCore.cs", 970)
            };
            var secretRegex = new Regex(@"\bsk-[A-Za-z0-9_-]{8,}", RegexOptions.CultureInvariant);
            foreach (var (rel, cap) in modifiedCliHost)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                int lines = File.ReadAllLines(full).Length;
                Assert(lines <= cap, $"{rel} exceeded line cap ({lines} > {cap}).");
                Assert(!secretRegex.IsMatch(File.ReadAllText(full)), $"{rel} contains forbidden sk- secret token.");
            }
        });
    }
}
