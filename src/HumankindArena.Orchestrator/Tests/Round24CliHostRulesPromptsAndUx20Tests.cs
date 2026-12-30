using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 24 Track 2 (CliHost Rules/Prompts/Formula Hygiene, Era 6 UX &amp; Manuals) verification suite:
/// C-P0-1: Pollution EndGame trigger disabled vs active Atmosphere/Territory tiers across all 5 rules sites;
/// C-P0-2: [L2.3] starvation fix (compact End-Game Rules, EmpireInfo dedup, hoisted Resource Ledger/Stars/Advance/Affinity);
/// C-P0-3: Defensive internal bookkeeping formula filter, Effect_ReligionBonus_, redundant district/stat echoes,
///         Vassal Tribute &amp; ArmySlotUnlocks/EraStarCatchup humanization;
/// C-P1-1: False-positive OtherHasDemand fix, renounced grievance filter, suspended trade legend omission,
///         3/3 met majors fit in [L2.9], and empty Independent Peoples header guard;
/// C-P1-2: AirProduction Aerodromes vs Airports, Rail/Ground Transit separation, patrol coverage summary,
///         single-city blocked cost omission, and NationalProjects per-city buildable/blocked summary;
/// C-P1-3: Third-party reinforcement collapsing &amp; compact civics default view with targetId="all";
/// C-P2:   MapCityLens NaturalReserve legacy gate, PanelInspectorCore §7, PromptL1Digest comment, manuals 00..06 hygiene,
///         zero LegacyMercuryDb loading on live >=0.6.20 views, and strict line caps.
/// </summary>
public static class Round24CliHostRulesPromptsAndUx20Tests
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

    private static EmpireCompleteHumanView BuildLive0620Era6View(int seat = 1, int turn = 420)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20", GameId = "r24_live_test", LoadId = "r24_load_1",
                EmpireIndex = seat, EmpireName = "Turks", Turn = turn, SandboxFrame = 12400,
                WorldWidth = 76, WorldHeight = 43, WorldWrap = true, NumberOfMajorEmpires = 4,
                IsAlive = true, OwnFame = 17375f, OwnFameExact = 17375m, OwnFameRank = 0,
                FameLeaderboardEnabled = true, GameSpeedMultiplier = 0.67f,
                EndGame = new EndGameStatusDto
                {
                    ActiveDefinitionName = "EndGameDefinition_LastHumanStanding",
                    DefinitionName = "EndGameDefinition_LastHumanStanding",
                    EndGameStatus = "NotEnded",
                    IsEndless = false,
                    IsInPostEndGame = false,
                    BlockContinueGame = false,
                    Conditions = new List<EndGameConditionDto>
                    {
                        new() { TypeName = "AllEmpireVassalized", DefinitionName = "EndGameCondition_AllPlayerVassalized", IsEnabled = true, IsHidden = false },
                        new() { TypeName = "EmpireEliminated", DefinitionName = "EndGameCondition_EmpireEliminated", IsEnabled = true, IsHidden = false },
                        new() { TypeName = "Pollution", DefinitionName = "EndGameCondition_Pollution", IsEnabled = false, IsHidden = false }
                    }
                },
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Indians", CurrentFactionName = "Civilization_Era6_India", Fame = 9100f, FameExact = 9100m, EraIndex = 6, Rank = 2, IsAlive = true },
                    new() { EmpireIndex = seat, EmpireName = "Turks", CurrentFactionName = "Civilization_Era6_Turkey", Fame = 17375f, FameExact = 17375m, EraIndex = 6, Rank = 0, IsSelf = true, IsAlive = true },
                    new() { EmpireIndex = 2, EmpireName = "Brazilians", CurrentFactionName = "Civilization_Era6_Brazil", Fame = 9400f, FameExact = 9400m, EraIndex = 6, Rank = 1, IsAlive = true },
                    new() { EmpireIndex = 3, EmpireName = "Soviets", CurrentFactionName = "Civilization_Era6_USSR", Fame = 8200f, FameExact = 8200m, EraIndex = 6, Rank = 3, IsAlive = true }
                },
                EmpireInfo = new EmpireInfoExtraDto
                {
                    CurrentAgentCount = 0f, CurrentAgentCountExact = 0m,
                    OverallAgentCount = 0f, OverallAgentCountExact = 0m,
                    StrategicResourceAccessCount = 18f, StrategicResourceAccessCountExact = 18m,
                    LuxuryResourceAccessCount = 24f, LuxuryResourceAccessCountExact = 24m,
                    EmpireStability = 96f, EmpireStabilityExact = 96m,
                    EmpireStabilityDefinitionName = "EmpireStability_VeryStable",
                    ResearchStock = 3200f, ResearchStockExact = 3200m,
                    CurrentTechnologyInfo = new CurrentTechnologyInfoDto { TechnologyDefinitionName = "Technology_Era6_10", LocalizedName = "Nuclear Fusion", TechnologyEraIndex = 6, ResearchCostExact = 8000m, NumberOfRemainingResearchTurn = 2 },
                    ArmyUnitSlotUnlockInfos = new List<EmpireArmyUnitSlotUnlockDto>
                    {
                        new() { EraIndex = 2, UnlockedByDatatableElementType = "TechnologyDefinition", UnlockedByDatatableElementName = "Technology_Era2_12" }
                    },
                    EraStarCatchupInfos = new List<EraStarCatchupInfoDto>
                    {
                        new() { EraStarCatchupDefinitionName = "Fame_EraStar_Catchup", ScoreExact = 20m, ThresholdExact = 100m, PointsPerTurnExact = 5m, Level = 0 }
                    }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 6, CurrentFactionName = "Civilization_Era6_Turkey", CurrentFactionLocalizedName = "Turks",
                AffinityOrientation = "Farmer", EraStarsEarned = 21, EraStarsRequired = 0,
                IsNextEraUnlocked = false,
                LegacyTraitNames = new List<string>
                {
                    "LegacyTrait_Era0_Food", "LegacyTrait_Era1_ZhouChina", "LegacyTrait_Era2_Carthage",
                    "LegacyTrait_Era3_Khmer", "LegacyTrait_Era4_Venice", "LegacyTrait_Era5_Siam", "LegacyTrait_Era6_Turkey"
                },
                EraStars = new List<EraStarDto>
                {
                    new() { DefinitionName = "EraStar_Builder", LocalizedOrientation = "Builder", Orientation = "Builder", CurrentScore = 180f, CurrentScoreExact = 180m, UnlockedLevel = 3, MaxLevel = 3, NextThreshold = 150f },
                    new() { DefinitionName = "EraStar_Scientist", LocalizedOrientation = "Scientist", Orientation = "Scientist", CurrentScore = 92f, CurrentScoreExact = 92m, UnlockedLevel = 3, MaxLevel = 3, NextThreshold = 80f },
                    new() { DefinitionName = "EraStar_Merchant", LocalizedOrientation = "Merchant", Orientation = "Merchant", CurrentScore = -2147483f, CurrentScoreExact = -2147483m, UnlockedLevel = 3, MaxLevel = 3, NextThreshold = 200000f }
                }
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 25623.28f, MoneyStockExact = 25623.28m,
                MoneyNet = 4200f, MoneyNetExact = 4200m,
                UnitCollectionUpkeep = -4500f, UnitCollectionUpkeepExact = -4500m,
                InfluenceStock = 866392f, InfluenceStockExact = 866392m,
                InfluenceNet = 7056.4f, InfluenceNetExact = 7056.4m,
                ResearchNet = 6800f, ResearchNetExact = 6800m,
                FaithTotal = 950f, FaithTotalExact = 950m,
                Stability = 96f, CityCap = 10, CityCountingTowardCap = 10,
                PollutionEnabled = false,
                EmpirePollutionNetExact = 45m, EmpirePollutionStockExact = 1800m,
                GlobalPollutionNetExact = 140m, GlobalPollutionStockExact = 9200m,
                GlobalEndGamePollutionThresholdExact = 30000m,
                Resources = new List<EmpireResourceStateDto>
                {
                    new() { Name = "Strategic05", MapResourceName = "Resource_Strategic05", LocalizedName = "Oil", IsStrategic = true, HasAppeared = true, IsDiscovered = true, IsExtractionUnlocked = true, TotalAccessCount = 6, ProducedAccessCount = 6 },
                    new() { Name = "Strategic06", MapResourceName = "Resource_Strategic06", LocalizedName = "Aluminium", IsStrategic = true, HasAppeared = true, IsDiscovered = true, IsExtractionUnlocked = true, TotalAccessCount = 5, ProducedAccessCount = 5 },
                    new() { Name = "Strategic07", MapResourceName = "Resource_Strategic07", LocalizedName = "Uranium", IsStrategic = true, HasAppeared = true, IsDiscovered = true, IsExtractionUnlocked = true, TotalAccessCount = 4, ProducedAccessCount = 4 },
                    new()
                    {
                        Name = "Luxury01", MapResourceName = "Resource_Luxury01", LocalizedName = "Silk", IsStrategic = false,
                        HasAppeared = true, IsDiscovered = true, IsExtractionUnlocked = true, TotalAccessCount = 4, ProducedAccessCount = 4,
                        EffectLines = new List<string> { "+4 Stability on Cities", "+2 Food on Food Farmers Quarter", "TotalOutput +Source.FoodProduced" },
                        WondrousDefinitionName = "Extension_Wondrous_Luxury01",
                        WondrousEffectLines = new List<string> { "+10% Money on all Cities", "ExtensionDistrictsCount +1 on Settlement", "ResourceAccessProduced +Source.ResourceAccessFromDeposit" }
                    }
                }
            },
            LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = seat, Turn = turn, SandboxFrame = 12400,
                ClimateAndTimeline = new ClimateAndTimelineDto
                {
                    IsPollutionDisabled = true,
                    HasWorldPollutionStarted = true,
                    AtmospherePollutionLevel = 1,
                    AtmospherePollutionStatusName = "Low Pollution",
                    WorldAtmospherePollutionStockExact = 9200m,
                    WorldAtmospherePollutionNetExact = 140m,
                    AtmosphereWorldSizeFactorExact = 1.5m,
                    AtmospherePollutionTiers = new List<AtmospherePollutionTierDto>
                    {
                        new() { Level = 0, LevelName = "Level0", ThresholdExact = 5000m, StatusName = "Low Pollution", TopPolluterFameBonusExact = -250m },
                        new() { Level = 1, LevelName = "Level1", ThresholdExact = 15000m, StatusName = "High Pollution", TopPolluterFameBonusExact = -500m }
                    }
                }
            },
            Diplomacy = new DiplomacyCompleteState
            {
                ExpansionActive = false,
                LiegeEmpireIndex = -1,
                VassalEmpireIndices = new List<int> { 2 },
                LiegeTributeReceivedFromVassalsExact = 90m
            }
        };
    }

    public static int RunStandalone()
    {
        int passed = 0;
        var failures = new List<string>();
        Console.WriteLine("=== RUNNING ROUND 24 TRACK 2 (CLIHOST RULES, PROMPTS, UX & MANUALS) TESTS ===");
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
        Console.WriteLine($"=== ROUND 24 TRACK 2 SUMMARY: {passed} PASSED, {failures.Count} FAILED ===");
        return failures.Count == 0 ? 0 : 1;
    }

    public static void Run(Action<string, Action> run)
    {
        run("R24-C-P0-1: CurrentRulesPanel reconciles all 5 Pollution EndGame-disabled + active Atmosphere tiers sites while preserving truly disabled matches", () =>
        {
            var view = BuildLive0620Era6View();
            var rules = new MatchRulesSnapshotDto
            {
                GameId = view.Meta.GameId,
                DatabaseRevision = 42,
                GameSpeed = new GameSpeedRulesDto { DefinitionName = "GameSpeed_Fast", LocalizedName = "Fast", PollutionDefinitionName = "PollutionDefinition_Fast" },
                EndGame = new EndGameRulesDto
                {
                    DefinitionName = "EndGameDefinition_LastHumanStanding",
                    Conditions = new List<EndGameConditionRuleDto>
                    {
                        new() { DefinitionName = "EndGameCondition_EmpireEliminated", TypeName = "EmpireEliminated", IsEnabled = true },
                        new() { DefinitionName = "EndGameCondition_Pollution", TypeName = "Pollution", IsEnabled = false }
                    }
                },
                PollutionAndClimate = new PollutionAndClimateRulesDto
                {
                    PollutionDefinitionName = "PollutionDefinition_Fast",
                    IsPollutionDisabled = true,
                    WorldSizeFactorExact = 1.5m,
                    BaseEndGamePollutionThresholdExact = 20000m,
                    EffectiveEndGamePollutionThresholdExact = 30000m,
                    AtmosphereTiers = new List<PollutionTierRuleDto>
                    {
                        new() { LevelIndex = 1, EffectiveThresholdExact = 5000m, BaseThresholdExact = 3333m, StatusName = "LowPollution", LocalizedStatusName = "Low Pollution" }
                    }
                },
                VisibleSessionOptions = new Dictionary<string, string>
                {
                    ["GameOption_Pollution"] = "Default",
                    ["GameOption_PollutionEnabled"] = "False"
                }
            };

            const string expectedPhrase = "Pollution EndGame trigger: disabled; Atmosphere/Territory pollution tiers remain active";
            string summary = CurrentRulesPanel.Format(view, rules, null, "summary");
            string speed = CurrentRulesPanel.Format(view, rules, null, "speed_endgame");
            string pol = CurrentRulesPanel.Format(view, rules, null, "pollution");
            string polOffline = CurrentRulesPanel.Format(view, null, null, "pollution");

            Assert(summary.Contains(expectedPhrase, StringComparison.Ordinal) &&
                   !summary.Contains("pollution system disabled", StringComparison.Ordinal),
                $"rules/summary must report EndGame disabled with active Atmosphere tiers:\n{summary}");
            Assert(speed.Contains("PollutionDefinition_Fast (" + expectedPhrase + ")", StringComparison.Ordinal) &&
                   speed.Contains("GameOption_Pollution = Default [" + expectedPhrase + "]", StringComparison.Ordinal) &&
                   speed.Contains(expectedPhrase, StringComparison.Ordinal) &&
                   !speed.Contains("overridden -> PollutionDefinition_Disabled", StringComparison.Ordinal) &&
                   !speed.Contains("pollutionSystem=DISABLED", StringComparison.Ordinal) &&
                   !speed.Contains("[inactive — overridden by GameOption_PollutionEnabled=False]", StringComparison.Ordinal),
                $"rules/speed_endgame must fix all 3 Pollution truth contradictions when Atmosphere tiers are active:\n{speed}");
            Assert(pol.Contains("- Status: " + expectedPhrase, StringComparison.Ordinal) &&
                   !pol.Contains("Pollution is DISABLED in this match", StringComparison.Ordinal),
                $"rules/pollution must not claim Pollution is DISABLED when Atmosphere tiers are active:\n{pol}");
            Assert(polOffline.Contains("- Status: " + expectedPhrase, StringComparison.Ordinal) &&
                   polOffline.Contains("AtmosphereState: Started=yes", StringComparison.Ordinal) &&
                   !polOffline.Contains("Pollution is DISABLED in this match", StringComparison.Ordinal),
                $"Offline view-only rules/pollution must match active Atmosphere tiers:\n{polOffline}");

            // Truly disabled match (no active atmosphere tiers) MUST still emit disabled semantics across all 5 sites.
            view.LateSocietyEconomy = null;
            string sumDis = CurrentRulesPanel.Format(view, rules, null, "summary");
            string spdDis = CurrentRulesPanel.Format(view, rules, null, "speed_endgame");
            string polDis = CurrentRulesPanel.Format(view, rules, null, "pollution");
            Assert(sumDis.Contains("Pollution end condition: disabled in this match (pollution system disabled).", StringComparison.Ordinal) &&
                   spdDis.Contains("overridden -> PollutionDefinition_Disabled", StringComparison.Ordinal) &&
                   spdDis.Contains("pollutionSystem=DISABLED (inactive in this match)", StringComparison.Ordinal) &&
                   spdDis.Contains("[inactive — overridden by GameOption_PollutionEnabled=False]", StringComparison.Ordinal) &&
                   polDis.Contains("Status: Pollution is DISABLED in this match", StringComparison.Ordinal),
                "Truly disabled match (no active atmosphere tiers) must preserve disabled status across all 5 sites.");
        });

        run("R24-C-P0-2: [L2.3] End-Game Rules compact, EmpireInfo prompt dedup, and Strategic Ledger + Era Stars + Advance + use_affinity survive Guard 0 & Guard 2", () =>
        {
            var view = BuildLive0620Era6View();
            view.EraAndCulture.CurrentEraIndex = 5;
            view.EraAndCulture.EraStarsRequired = 7;
            view.EraAndCulture.IsNextEraUnlocked = true;
            view.EraAndCulture.HasChosenNextFaction = false;
            view.EraAndCulture.NextEraCultureOptions = new List<NextCultureOptionDto>
            {
                new() { FactionName = "Civilization_Era6_Turkey", LocalizedName = "Turks", Orientation = "Farmer", IsAvailable = true, LegacyTraitName = "LegacyTrait_Era6_Turkey" },
                new() { FactionName = "Civilization_Era6_Japan", LocalizedName = "Japanese", Orientation = "Scientist", IsAvailable = true, LegacyTraitName = "LegacyTrait_Era6_Japan" }
            };
            view.EraAndCulture.AffinityTargets = new AffinityChoiceSet
            {
                ViewerEmpireIndex = view.Meta.EmpireIndex, Turn = view.Meta.Turn, SandboxFrame = view.Meta.SandboxFrame,
                Ability = "agrarian_steal_pop",
                Targets = new List<AffinityChoice>
                {
                    new() { TargetId = 818UL, FailureFlags = "None", CityOrderValid = true },
                    new() { TargetId = 819UL, FailureFlags = "None", CityOrderValid = true }
                }
            };
            // Seed heavy armies upkeep + short-supplied foreign licenses to test tail deferral
            for (int i = 0; i < 12; i++)
            {
                view.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = (ulong)(33000 + i), OwnerEmpireIndex = 1, Column = 10 + i, Row = 10,
                    UnitsTotalCount = 6, UpkeepExact = 500m + i * 50m, CombatStrengthExact = 100m
                });
            }
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 0, OtherEmpireName = "Indians", DiplomaticState = "Peace",
                ExternalTrade = new TradePartnerStateDto
                {
                    RoadStatus = "Active", CurrentUpkeepExact = 350m, IsLuxuryTradeAllowed = true, IsStrategicTradeAllowed = true,
                    Offers = Enumerable.Range(1, 8).Select(i => new TradedResourceOfferDto
                    {
                        ResourceName = $"Luxury0{i}", ResourceType = $"Resource0{i}", LocalizedName = $"Luxury {i}",
                        AvailableCount = 2, PurchasedCount = 2, ReceivedCount = 0
                    }).ToList()
                }
            });

            // Compact EmpireInfo omits duplicates in turn prompt while keeping them in economy/empire panels
            var compactInfo = string.Join("\n", V065FollowupRenderFacts.BuildEmpireInfoExtraLines(view.Meta.EmpireInfo, compact: true, view));
            var fullInfo = string.Join("\n", V065FollowupRenderFacts.BuildEmpireInfoExtraLines(view.Meta.EmpireInfo, compact: false, view));
            Assert(!compactInfo.Contains("Empire Research", StringComparison.Ordinal) &&
                   !compactInfo.Contains("EmpireStability=", StringComparison.Ordinal) &&
                   !compactInfo.Contains("ArmySlotUnlocks=", StringComparison.Ordinal) &&
                   !compactInfo.Contains("EraStarCatchup=", StringComparison.Ordinal),
                $"Compact EmpireInfo must omit duplicated prompt fields:\n{compactInfo}");
            Assert(fullInfo.Contains("Empire Research", StringComparison.Ordinal) &&
                   fullInfo.Contains("EmpireStability=96", StringComparison.Ordinal) &&
                   fullInfo.Contains("ArmySlotUnlocks=", StringComparison.Ordinal) &&
                   fullInfo.Contains("EraStarCatchup=", StringComparison.Ordinal),
                $"Non-compact EmpireInfo must preserve full panel detail:\n{fullInfo}");

            var manuals = new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"));
            var (prompt, _) = TurnPromptAssembler.Assemble(view, manuals);
            int l23Start = prompt.IndexOf("## [L2.3]", StringComparison.Ordinal);
            int l24Start = prompt.IndexOf("## [L2.4]", StringComparison.Ordinal);
            string l23 = prompt[l23Start..l24Start];

            string egLine = l23.Split('\n').First(l => l.Contains("- **End-Game Rules (engine truth)**", StringComparison.Ordinal)).Trim();
            Assert(egLine.Length <= 320 && egLine.Contains("view_panel(tab=\"rules\", targetId=\"speed_endgame\")", StringComparison.Ordinal),
                $"Live >=0.6.20 End-Game Rules line must stay <=320 chars with rules pointer (len={egLine.Length}):\n{egLine}");

            int iLed = l23.IndexOf("Empire Strategic & Luxury Resource Ledger", StringComparison.Ordinal);
            int iStar = l23.IndexOf("Era Star Categories", StringComparison.Ordinal);
            int iAdv = l23.IndexOf("ERA TRANSITION UNLOCKED", StringComparison.Ordinal);
            int iTraits = l23.IndexOf("Permanent Legacy Traits", StringComparison.Ordinal);
            int iUpkeep = l23.IndexOf("Top Military Upkeep", StringComparison.Ordinal);
            Assert(iLed > 0 && iStar > iLed && iAdv > iStar && (iTraits < 0 || iTraits > iAdv) && (iUpkeep < 0 || iUpkeep > iLed),
                $"L2.3 must hoist Resource Ledger -> Era Stars -> ERA TRANSITION UNLOCKED ahead of Permanent Legacy Traits and deferred Upkeep:\n{l23}");
            // Verify everything through ERA TRANSITION UNLOCKED fits even inside Guard 2 cap (4,200 chars)!
            int advEnd = l23.IndexOf('\n', iAdv);
            Assert(advEnd > 0 && advEnd <= 4200,
                $"Strategic Ledger + Era Stars + ERA TRANSITION UNLOCKED must fit strictly inside Guard 2 cap 4,200 (advEnd={advEnd}):\n{l23}");
        });

        run("R24-C-P0-3: Defensive formula filter, Effect_ReligionBonus_, redundant echoes, Vassal Tribute & EmpireInfo humanization", () =>
        {
            // (a) Internal bookkeeping formula detection & stripping across constructible, wonder, manufactory, luxury, civic, tenet
            string[] internalFormulas =
            {
                "ExtensionDistrictsCount +1 on Settlement",
                "MaxLifeTimeBeforeDecay +20",
                "VisionHeight +1",
                "TotalOutput +Source.FoodProduced + Source.IndustryProduced",
                "ResourceAccessProduced +Source.ResourceAccessFromDeposit",
                "BaseStrength +Source.LandCombatStrength",
                "AttackRange +Source.LandAttackRange",
                "AntiAirCombatStrength +Source.CombatStrength",
                "SiegeWorksNet +Source.LandSiegeWorksNet"
            };
            foreach (string f in internalFormulas)
                Assert(OfficialEnglishLocalization.IsInternalBookkeepingFormulaLine(f),
                    $"Internal bookkeeping formula not detected: '{f}'");

            var mixedLines = internalFormulas.Concat(new[]
            {
                "+2 Food on Food Farmers Quarter",
                "+10 Fortification District Fortification",
                "+2 Movement Speed Naval Movement Speed on Naval Unit",
                "+1 Workplace slot Farmers Slot on City per Food Farmers Quarter"
            }).ToList();

            string? catDesc = EnginePanelInspector.FormatCatalogItemDescription("Extension_Test", 400, mixedLines, pollutionDisabled: false, allowLegacyDb: false);
            Assert(catDesc != null &&
                   catDesc.Contains("+2 Food on Farmers Quarter", StringComparison.Ordinal) &&
                   catDesc.Contains("+10 District Fortification", StringComparison.Ordinal) &&
                   catDesc.Contains("+2 Naval Movement Speed on Naval Unit", StringComparison.Ordinal) &&
                   catDesc.Contains("+1 Farmers Slot on City per Farmers Quarter", StringComparison.Ordinal) &&
                   !catDesc.Contains("ExtensionDistrictsCount", StringComparison.Ordinal) &&
                   !catDesc.Contains("MaxLifeTimeBeforeDecay", StringComparison.Ordinal) &&
                   !catDesc.Contains("VisionHeight", StringComparison.Ordinal) &&
                   !catDesc.Contains("Source.", StringComparison.Ordinal) &&
                   !catDesc.Contains("Food Farmers Quarter", StringComparison.Ordinal) &&
                   !catDesc.Contains("Fortification District Fortification", StringComparison.Ordinal) &&
                   !catDesc.Contains("Movement Speed Naval Movement Speed", StringComparison.Ordinal),
                $"Catalog formatter must filter internal formulas and clean redundant echoes. Got:\n{catDesc}");

            var wonder = new ArtificialWonderDto { DefinitionName = "Extension_ArtificialWonder_Test", Status = "Built", EffectLines = mixedLines };
            string? wDesc = EnginePanelInspector.ResolveWonderEffectDescription(wonder, 400, bridgePopulatedAny: true, allowLegacyDb: false);
            Assert(wDesc != null && wDesc.Contains("+2 Food on Farmers Quarter", StringComparison.Ordinal) &&
                   !wDesc.Contains("ExtensionDistrictsCount", StringComparison.Ordinal) && !wDesc.Contains("Source.", StringComparison.Ordinal),
                $"Wonder formatter leaked internal formula or redundant echo:\n{wDesc}");

            var view = BuildLive0620Era6View();
            string? mDesc = EnginePanelInspector.ResolveCleanWondrousEffect(view.Economy.Resources.Last(), "Extension_Wondrous_Luxury01", bridgePopulatedAny: true);
            string? lDesc = EnginePanelInspector.ResolveCompactLuxuryEffect(view.Economy.Resources.Last(), bridgePopulatedAny: true);
            Assert(mDesc == "+10% Money on all Cities" && lDesc == "+4 Stability on Cities; +2 Food on Farmers Quarter",
                $"Manufactory/Luxury formatter mismatch: m='{mDesc}', l='{lDesc}'");

            // (b) Effect_ReligionBonus_ humanization
            var enMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["%ReligionTenet_Tier4_Tenet01Title"] = "Undertake Monumental Projects"
            };
            string relLabel = OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_ReligionBonus_Tier4_Tenet01_StateReligion", enMap);
            Assert(relLabel.Contains("Undertake Monumental Projects", StringComparison.Ordinal) &&
                   relLabel.Contains("State Religion", StringComparison.Ordinal) &&
                   relLabel.Contains("(Effect_ReligionBonus_Tier4_Tenet01_StateReligion)", StringComparison.Ordinal),
                $"Effect_ReligionBonus_ humanization failed: '{relLabel}'");

            // (c) CivicChoice EffectLines clean redundant district/stat echoes
            view.CultureAndCivics.CivicEffectsPopulatedByBridge = true;
            view.CultureAndCivics.Civics = new List<CivicStateDto>
            {
                new()
                {
                    DefinitionName = "Civics_Test01", LocalizedName = "Agrarian Charter", Status = "Available", CanEnactNow = true,
                    Choices = new List<CivicChoiceDto>
                    {
                        new() { ChoiceIndex = 0, Name = "Civics_Test01_Choice01", LocalizedName = "Freeholders", EffectLines = new List<string> { "+2 Food on Food Farmers Quarter", "+10 Fortification District Fortification", "VisionHeight +2" } }
                    }
                }
            };
            string civPanel = EnginePanelInspector.InspectPanel(view, "civics", null);
            Assert(civPanel.Contains("+2 Food on Farmers Quarter", StringComparison.Ordinal) &&
                   civPanel.Contains("+10 District Fortification", StringComparison.Ordinal) &&
                   !civPanel.Contains("Food Farmers Quarter", StringComparison.Ordinal) &&
                   !civPanel.Contains("VisionHeight", StringComparison.Ordinal),
                $"Civics panel must clean redundant echoes and filter internal formulas:\n{civPanel}");

            // (d) Vassal tribute humanized on live >=0.6.20 views; ArmySlotUnlocks & Fame_EraStar_Catchup humanized
            view.Economy.MoneyBreakdown.Add(new PropertyBreakdownLineDto
            {
                SourceType = "MajorEmpire", DescriptorName = "Effect_Vassal_Tribute", Operation = "Add", GainExact = 90m
            });
            string econPanel = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econPanel.Contains("**Vassal Tribute Received**: `+90.0/t`", StringComparison.Ordinal) &&
                   !econPanel.Contains("Effect_Vassal_Tribute", StringComparison.Ordinal) &&
                   !econPanel.Contains("Operation=Add", StringComparison.Ordinal),
                $"Live >=0.6.20 economy panel must humanize Vassal tribute without raw Effect_Vassal_Tribute | Operation=Add:\n{econPanel}");
            Assert(econPanel.Contains("Era 2:", StringComparison.Ordinal) &&
                   !econPanel.Contains("Era2/TechnologyDefinition/", StringComparison.Ordinal) &&
                   econPanel.Contains("Competitive Spirit", StringComparison.Ordinal),
                $"Economy panel must humanize ArmySlotUnlocks and Fame_EraStar_Catchup:\n{econPanel}");
        });

        run("R24-C-P1-1: False-positive OtherHasDemand fix, renounced grievance filter, suspended trade legend omission, 3/3 majors fit & no empty minors header", () =>
        {
            // (a) Outbound-only demand: Propose* has PendingDemand + AcceptDemands reports OtherHasNoDemand -> HasIncomingProposalLock MUST be false!
            var outboundOnlyRel = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2, OtherEmpireName = "Brazilians", DiplomaticState = "Peace",
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "ProposeEconomicalAgreement", IsAvailable = false, FailureFlags = "OwnerHasDemand, PendingDemand" },
                    new() { Action = "AcceptDemands", IsAvailable = false, FailureFlags = "OtherHasNoDemand" },
                    new() { Action = "RefuseDemands", IsAvailable = false, FailureFlags = "OtherHasNoDemand" },
                    new() { Action = "StallForTime", IsAvailable = false, FailureFlags = "OtherHasNoDemand" },
                    new() { Action = "WithdrawDemands", IsAvailable = true, CanAfford = true, FailureFlags = "None" }
                }
            };
            Assert(!EnginePanelInspector.HasIncomingProposalLock(outboundOnlyRel),
                "HasIncomingProposalLock must return false when only outbound demand exists (Accept/Refuse/Stall report OtherHasNoDemand).");

            var realIncomingRel = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 3, OtherEmpireName = "Soviets", DiplomaticState = "Peace",
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "ProposeEconomicalAgreement", IsAvailable = false, FailureFlags = "OtherHasDemand" },
                    new() { Action = "AcceptDemands", IsAvailable = true, CanAfford = true, FailureFlags = "None" }
                }
            };
            Assert(EnginePanelInspector.HasIncomingProposalLock(realIncomingRel),
                "HasIncomingProposalLock must still return true when OtherHasDemand is present.");

            // (b) Renounced grievance omitted; Suspended trade omits 285-char OneTimePrice legend; 3/3 majors fit; no empty minors header
            var view = BuildLive0620Era6View();
            view.Diplomacy.Grievances = new List<GrievanceDto>
            {
                new() { Index = 1, AggrievedEmpireIndex = 1, OffenderEmpireIndex = 2, GrievanceType = "ActiveClaim", Status = "Active", TargetGainType = "Money", MoneyValueExact = 3000m, TurnCreated = 415 },
                new() { Index = 2, AggrievedEmpireIndex = 1, OffenderEmpireIndex = 0, GrievanceType = "AlreadyRenouncedClaim", Status = "Renounced", Renounced = true, TargetGainType = "Money", MoneyValueExact = 1000m, TurnCreated = 400 }
            };
            foreach (var (idx, name, state, atWar, road) in new[] { (0, "Indians", "Alliance", false, "Suspended"), (2, "Brazilians", "VassalToLiege", false, "Active"), (3, "Soviets", "War", true, "Suspended") })
            {
                view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
                {
                    OtherEmpireIndex = idx, OtherEmpireName = name, OtherFactionName = $"Civilization_Era6_{name}",
                    OtherEraIndex = 6, DiplomaticState = state, IsAtWar = atWar, MyWarSupport = 100f, TheirWarSupport = 35f,
                    ActiveAgreements = "OpenBorder, Trade",
                    AvailableActions = new List<DiplomaticActionOptionDto>
                    {
                        new() { Action = "ProposeEconomicalAgreement", IsAvailable = false, FailureFlags = "OwnerHasDemand, PendingDemand" },
                        new() { Action = "AcceptDemands", IsAvailable = false, FailureFlags = "OtherHasNoDemand" },
                        new() { Action = "DeclareFormalWar", IsAvailable = !atWar, CanAfford = true, FailureFlags = "None" },
                        new() { Action = "WithdrawDemands", IsAvailable = !atWar, CanAfford = true, FailureFlags = "None" }
                    },
                    ExternalTrade = new TradePartnerStateDto
                    {
                        RoadStatus = road, IsLuxuryTradeAllowed = false, IsStrategicTradeAllowed = false, CurrentUpkeepExact = 0m,
                        Offers = Enumerable.Range(1, 10).Select(k => new TradedResourceOfferDto
                        {
                            ResourceName = $"Luxury0{k}", ResourceType = $"Resource0{k}", LocalizedName = $"Lux{k}",
                            AvailableCount = 2, PurchasedCount = k <= 2 ? 1 : 0
                        }).ToList()
                    }
                });
            }
            for (int mi = 4; mi <= 7; mi++)
            {
                view.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
                {
                    MinorEmpireIndex = mi, Name = $"Minor_{mi}", Status = "Zenith", IsPeaceful = true,
                    RemainingLifeTurnsExact = 25m, MyPatronageStockExact = 120m, TerritoryIndices = new List<int> { 20 + mi }
                });
            }

            var manuals = new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"));
            var (prompt, _) = TurnPromptAssembler.Assemble(view, manuals);
            int l29Start = prompt.IndexOf("## [L2.9]", StringComparison.Ordinal);
            int l3Start = prompt.IndexOf("<!-- LAYER 3", StringComparison.Ordinal);
            string l29 = l3Start > l29Start ? prompt[l29Start..l3Start] : prompt[l29Start..];

            Assert(l29.Contains("ActiveClaim", StringComparison.Ordinal) &&
                   !l29.Contains("AlreadyRenouncedClaim", StringComparison.Ordinal),
                $"[L2.9] must filter Status==Renounced grievances:\n{l29}");
            Assert(!l29.Contains("_OneTimePrice=instant per-copy fee", StringComparison.Ordinal),
                $"[L2.9] must omit OneTimePrice trade pricing legend when Road=Suspended or Lux/Strat disallowed:\n{l29}");
            Assert(!l29.Contains("holds a demand blocking proposals (`OtherHasDemand`)", StringComparison.Ordinal),
                $"[L2.9] must NOT emit false-positive OtherHasDemand on outbound-only demand:\n{l29}");
            Assert(l29.Contains("**Empire #0 `Indians`**", StringComparison.Ordinal) &&
                   l29.Contains("**Empire #2 `Brazilians`**", StringComparison.Ordinal) &&
                   l29.Contains("**Empire #3 `Soviets`**", StringComparison.Ordinal) &&
                   !l29.Contains("Omitted Met Major Empires", StringComparison.Ordinal),
                $"[L2.9] must fit all 3 met Major Empires without omitting rivals:\n{l29}");
            Assert(!l29.Contains("Known Independent Peoples (`minor_action`):\n  - *Omitted Independent Peoples", StringComparison.Ordinal) &&
                   !l29.Contains("Known Independent Peoples (`minor_action`):\r\n  - *Omitted Independent Peoples", StringComparison.Ordinal),
                $"[L2.9] must never emit an empty Independent Peoples header above Omitted Independent Peoples:\n{l29}");
        });

        run("R24-C-P1-2: AirProduction Aerodromes vs Airports, Rail/Ground Transit, patrol coverage, blocked single-city cost omission, and NationalProjects city summary", () =>
        {
            var view = BuildLive0620Era6View();
            int tileAerodrome = 10 * 76 + 12;
            int tileAirport = 12 * 76 + 18;
            int tileTrain = 14 * 76 + 22;
            view.Military.AirportTileIndices = new List<int> { tileAerodrome, tileAirport };
            view.Military.TrainStationTileIndices = new List<int> { tileTrain };
            view.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 1, OwnerEmpireIndex = 1, Patrolled = true },
                new() { TerritoryIndex = 2, OwnerEmpireIndex = 1, Patrolled = false },
                new() { TerritoryIndex = 3, OwnerEmpireIndex = 1, Patrolled = false },
                new() { TerritoryIndex = 9, OwnerEmpireIndex = 3, Patrolled = false }
            };
            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 1, Turn = view.Meta.Turn, SandboxFrame = view.Meta.SandboxFrame,
                TerritoryAirPatrols = new List<TerritoryAirPatrolDto>
                {
                    new() { TerritoryIndex = 1, OwnPatrollingUnitGuids = new List<ulong> { 501UL }, PatrollingUnitCount = 1 }
                }
            };
            string[] cityNames = { "Cahokia", "Kerma", "Memphis", "Thebes" };
            for (int c = 0; c < 4; c++)
            {
                var districts = new List<DistrictCompleteState>();
                if (c == 0) districts.Add(new DistrictCompleteState { DefinitionName = "Extension_Base_Airfield", TileIndex = tileAerodrome, Status = "Normal" });
                if (c == 1) districts.Add(new DistrictCompleteState { DefinitionName = "Extension_Base_Airport", TileIndex = tileAirport, Status = "Normal" });
                view.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = (ulong)(900 + c), Name = cityNames[c], Status = "City",
                    MainTerritoryIndex = c < 3 ? c + 1 : 3,
                    Districts = districts,
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new()
                        {
                            DefinitionName = "AirUnit_Era6_Common_CruiseMissile", Category = "Missile", IsPositionable = false,
                            IsAvailable = false, FailureFlags = "NoMissileSpawnPointAvailable", ProductionCostExact = 1000m,
                            CanBeBoughtOutWithMoney = true, BuyoutWithMoneyCost = 2000f
                        },
                        new()
                        {
                            DefinitionName = "Extension_NationalProject_SpaceRace_Level1", Category = "NationalProject", IsPositionable = true,
                            IsAvailable = c == 0, FailureFlags = c == 0 ? "None" : "NoValidTileInRegion", ProductionCostExact = 6350m
                        }
                    }
                });
            }
            view.WondersAndProjects.NationalProjectDefinitions = new List<NationalProjectDefinitionDto>
            {
                new()
                {
                    ViewerEmpireIndex = 1, Family = "NationalProjectFamily_SpaceRace",
                    DefinitionName = "Extension_NationalProject_SpaceRace_Level1",
                    NationalProjectLevel = 1, NeedToBeUnlocked = true, IsUnlocked = true, IsForbidden = false, ProductionCostExact = 6350m
                }
            };

            string airPanel = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(airPanel.Contains("Aerodromes (1): (12,10)[Cahokia]", StringComparison.Ordinal) &&
                   airPanel.Contains("AirportSpawnSites (1): (18,12)[Kerma]", StringComparison.Ordinal),
                $"AirProduction must distinguish Aerodromes (N) vs AirportSpawnSites (M):\n{airPanel}");
            Assert(airPanel.Contains("## Rail / Ground Transit", StringComparison.Ordinal) &&
                   airPanel.Contains("- Train stations: (22,14)", StringComparison.Ordinal) &&
                   !airPanel.Contains("| Train stations:", StringComparison.Ordinal),
                $"Live AirProduction must separate Train stations into ## Rail / Ground Transit:\n{airPanel}");
            Assert(airPanel.Contains("Air patrol coverage: 1 patrolled territories; 2 uncovered own/contested — view_panel(tab=\"military\", targetId=\"patrols\")", StringComparison.Ordinal),
                $"AirProduction must emit crisp 1-line patrol coverage summary:\n{airPanel}");
            // Single-city blocked missile row must omit misleading Ind=/$= costs!
            var missileLines = airPanel.Split('\n').Where(l => l.Contains("AirUnit_Era6_Common_CruiseMissile", StringComparison.Ordinal)).ToList();
            Assert(missileLines.Count > 0 && missileLines.All(l => !l.Contains("Ind=1000", StringComparison.Ordinal) && !l.Contains("$=2000", StringComparison.Ordinal)),
                $"Single-city blocked missile rows must omit misleading Ind/$/pop costs:\n{string.Join("\n", missileLines)}");

            string wondersPanel = EnginePanelInspector.InspectPanel(view, "wonders", null);
            Assert(wondersPanel.Contains("Buildable: Cahokia(6350); Blocked: 3 cities [NoValidTileInRegion]", StringComparison.Ordinal),
                $"NationalProjects must append per-city buildable vs blocked summary:\n{wondersPanel}");
        });

        run("R24-C-P1-3: Third-party battle reinforcements collapse cleanly and civics default view compacts with targetId=all preserving full catalog", () =>
        {
            var view = BuildLive0620Era6View();
            var battle = new BattleCompleteState
            {
                BattleGuid = 77001UL, AttackerEmpireIndex = 0, DefenderEmpireIndex = 3,
                BattleColumn = 20, BattleRow = 12, BattleState = "Round",
                Reinforcements = Enumerable.Range(0, 27).Select(i => new BattleReinforcementDto
                {
                    ArmyGuid = (ulong)(40000 + i), EmpireIndex = 1, IsVisibleToViewer = true,
                    OwnCandidate = true, IsThirdParty = true, CanJoinHere = false, DestinationTileIndex = -1,
                    DirectJoinFailure = new EngineFlags { EnumType = "BattleReinforcementFailureFlags", MaskHex = "0x4", Names = new[] { "InvalidPosition" } }
                }).ToList()
            };
            view.Military.ActiveBattles.Add(battle);

            string milPanel = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(milPanel.Contains("27 third-party armies cannot direct-join (`InvalidPosition`)", StringComparison.Ordinal) &&
                   !milPanel.Contains("armyId=`40010`", StringComparison.Ordinal),
                $"27 non-joining third-party armies must collapse cleanly by (IsThirdParty, reason):\n{milPanel}");

            // Unconfirmed third-party reinforcements also collapse cleanly
            foreach (var r in battle.Reinforcements) r.DirectJoinFailure = null;
            string milPanelUnc = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(milPanelUnc.Contains("27 non-joining third-party own armies (`CannotDirectJoin`)", StringComparison.Ordinal) &&
                   !milPanelUnc.Contains("armyId=`40010`", StringComparison.Ordinal),
                $"27 unconfirmed third-party armies must collapse cleanly:\n{milPanelUnc}");

            // 40-civic late-game tree: 1 Available + 31 Enacted + 8 Locked/Unknown
            view.CultureAndCivics.CivicEffectsPopulatedByBridge = true;
            var civs = new List<CivicStateDto>
            {
                new()
                {
                    DefinitionName = "Civics_Pending01", LocalizedName = "Nuclear Doctrine", Status = "Available", CanEnactNow = true, IsReversible = true,
                    Choices = new List<CivicChoiceDto>
                    {
                        new() { ChoiceIndex = 0, Name = "Civics_Pending01_Choice01", LocalizedName = "Deterrence", ShiftAxis = "Geopolitical", ShiftDelta = -3, EffectLines = new List<string> { "+10% Industry on Cities" } },
                        new() { ChoiceIndex = 1, Name = "Civics_Pending01_Choice02", LocalizedName = "Disarmament", ShiftAxis = "Geopolitical", ShiftDelta = 3, EffectLines = new List<string> { "+10 Stability on Cities" } }
                    }
                }
            };
            for (int i = 1; i <= 31; i++)
            {
                civs.Add(new CivicStateDto
                {
                    DefinitionName = $"Civics_Enacted{i:00}", LocalizedName = $"Enacted Law {i}", Status = "Enacted",
                    ActiveChoiceName = $"Civics_Enacted{i:00}_Choice01", LocalizedActiveChoiceName = $"Active Pick {i}",
                    CancelFailureFlags = "None", IsReversible = true,
                    Choices = new List<CivicChoiceDto>
                    {
                        new() { ChoiceIndex = 0, Name = $"Civics_Enacted{i:00}_Choice01", LocalizedName = $"Active Pick {i}", ShiftAxis = "Order", ShiftDelta = 2, EffectLines = new List<string> { "+5 Stability on Cities" } },
                        new() { ChoiceIndex = 1, Name = $"Civics_Enacted{i:00}_Choice02", LocalizedName = $"Inactive Alt {i}", ShiftAxis = "Order", ShiftDelta = -2, EffectLines = new List<string> { "+5 Money on Cities", "+10% Science on Research Quarters" } }
                    }
                });
            }
            for (int i = 1; i <= 8; i++)
            {
                civs.Add(new CivicStateDto
                {
                    DefinitionName = $"Civics_Locked{i:00}", LocalizedName = $"Locked Law {i}", Status = "Unknown",
                    ActivateFailureFlags = "MustBeAvailable",
                    Choices = new List<CivicChoiceDto>
                    {
                        new() { ChoiceIndex = 0, Name = $"Civics_Locked{i:00}_Choice01", LocalizedName = $"Locked A {i}", EffectLines = new List<string> { "+3 Food on Farmers Quarter" } },
                        new() { ChoiceIndex = 1, Name = $"Civics_Locked{i:00}_Choice02", LocalizedName = $"Locked B {i}", EffectLines = new List<string> { "+3 Industry on Makers Quarter" } }
                    }
                });
            }
            view.CultureAndCivics.Civics = civs;

            string defaultCiv = EnginePanelInspector.InspectPanel(view, "civics", null);
            string allCiv = EnginePanelInspector.InspectPanel(view, "civics", "all");
            string singleCiv = EnginePanelInspector.InspectPanel(view, "civics", "Civics_Enacted05");

            Assert(defaultCiv.Length < allCiv.Length * 0.70,
                $"Default civics view ({defaultCiv.Length}) must be significantly leaner than targetId=all ({allCiv.Length}).");
            Assert(defaultCiv.Contains("Civics_Pending01_Choice01", StringComparison.Ordinal) &&
                   defaultCiv.Contains("+10% Industry on Cities", StringComparison.Ordinal) &&
                   defaultCiv.Contains("Civics_Pending01_Choice02", StringComparison.Ordinal) &&
                   defaultCiv.Contains("+10 Stability on Cities", StringComparison.Ordinal) &&
                   defaultCiv.Contains("Active Pick 1", StringComparison.Ordinal) &&
                   defaultCiv.Contains("+5 Stability on Cities", StringComparison.Ordinal) &&
                   defaultCiv.Contains("Civics_Locked08", StringComparison.Ordinal) &&
                   !defaultCiv.Contains("+3 Food on Farmers Quarter", StringComparison.Ordinal),
                $"Default civics view must keep full pending civics + enacted active choices while folding locked choices:\n{defaultCiv[..Math.Min(1200, defaultCiv.Length)]}");
            Assert(allCiv.Contains("+3 Food on Farmers Quarter", StringComparison.Ordinal) &&
                   allCiv.Contains("+10% Science on Research Quarters", StringComparison.Ordinal) &&
                   singleCiv.Contains("+10% Science on Research Quarters", StringComparison.Ordinal),
                "targetId=\"all\" and single-civic lookup must preserve the complete expanded catalog.");
        });

        run("R24-C-P2: MapCityLens NaturalReserve legacy gate, PanelInspectorCore §7, manuals 00..06 hygiene, zero LegacyMercuryDb load & line caps", () =>
        {
            // (a) MapCityLens NaturalReserve hardcoding gated behind < 0.6.17
            var liveView = BuildLive0620Era6View();
            liveView.Map.HexTilesIncluded = true;
            liveView.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 1, OwnerEmpireIndex = 1, SettlementGuid = 901UL });
            liveView.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 10 * 76 + 10, Column = 10, Row = 10, TerritoryIndex = 1, TerrainType = "Grassland", VisibilityState = "LiveVisible" });
            liveView.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 901UL, Name = "Cahokia", Status = "City", Column = 10, Row = 10, MainTerritoryIndex = 1,
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = "Extension_Base_NaturalReserve", LocalizedName = "Nature Reserve", Category = "Extension",
                        IsPositionable = true, IsAvailable = true, Unicity = "Any",
                        ValidPlacementTilesTotalCount = 1,
                        ValidPlacementTiles = new List<DistrictPlacementOptionDto> { new() { TileIndex = 10 * 76 + 10, Column = 10, Row = 10, TerritoryIndex = 1 } }
                    }
                }
            });
            string liveMapCity = LiveMapDatabase.ExecuteMapCity(liveView, "901", previewItem: "Extension_Base_NaturalReserve");
            Assert(!liveMapCity.Contains("POI_NaturalModifier01..18", StringComparison.Ordinal),
                $"Live >=0.6.17 map_city must not emit hardcoded POI_NaturalModifier01..18 NaturalReserve prose:\n{liveMapCity}");

            liveView.Meta.BridgeVersion = "0.6.16";
            string legacyMapCity = LiveMapDatabase.ExecuteMapCity(liveView, "901", previewItem: "Extension_Base_NaturalReserve");
            Assert(legacyMapCity.Contains("POI_NaturalModifier01..18", StringComparison.Ordinal),
                $"Legacy <0.6.17 map_city must preserve NaturalReserve fallback:\n{legacyMapCity}");

            // (b) PanelInspectorCore §7 + Manuals 00..06 budgets, tabs, pollution clarity, footer note & dev-label scrub
            string hudLegend = EnginePanelInspector.FormatSettlementHudLegendPanelHeader();
            Assert(hudLegend.Contains("`read_manual(\"02\")` §7", StringComparison.Ordinal) &&
                   !hudLegend.Contains("§5", StringComparison.Ordinal),
                $"PanelInspectorCore HUD legend must point to `read_manual(\"02\")` §7: {hudLegend}");

            string root = FindRepoRoot();
            string m00 = File.ReadAllText(Path.Combine(root, "manuals", "00_core_rules_charter.md"));
            string m01 = File.ReadAllText(Path.Combine(root, "manuals", "01_neolithic_and_era_evolution.md"));
            string m02 = File.ReadAllText(Path.Combine(root, "manuals", "02_settlements_districts_and_economy.md"));
            string m03 = File.ReadAllText(Path.Combine(root, "manuals", "03_military_movement_and_combat_commander.md"));
            string m04 = File.ReadAllText(Path.Combine(root, "manuals", "04_diplomacy_grievances_and_war_support.md"));
            string m06 = File.ReadAllText(Path.Combine(root, "manuals", "06_action_tools_and_protocol_reference.md"));

            Assert(m00.Length is >= 14_960 and <= 15_580,
                $"Manual 00 must remain strictly inside 14,960..15,580 chars (got {m00.Length}).");
            Assert(m00.Contains("deeds", StringComparison.Ordinal) && m00.Contains("minors", StringComparison.Ordinal) &&
                   m00.Contains("messages", StringComparison.Ordinal) && m00.Contains("territories", StringComparison.Ordinal) &&
                   m00.Contains("notes", StringComparison.Ordinal) && m00.Contains("Atmosphere/Territory pollution tiers", StringComparison.Ordinal),
                "Manual 00 must list all view_panel tabs and clarify Atmosphere/Territory pollution tiers.");
            Assert(m01.Contains("Atmosphere/Territory pollution tiers", StringComparison.Ordinal) &&
                   m02.Contains("bottom of `view_panel(tab=\"cities\")`", StringComparison.Ordinal) &&
                   m02.Contains("panel footer", StringComparison.Ordinal) &&
                   !m02.Contains("top of `view_panel(tab=\"cities\")`", StringComparison.Ordinal),
                "Manuals 01 & 02 must clarify Pollution tiers and Cities HUD Legend bottom/footer placement.");
            Assert(!m03.Contains("(v0.6.5)", StringComparison.Ordinal) &&
                   !m04.Contains("(v0.6.5)", StringComparison.Ordinal) &&
                   !m06.Contains("(v0.6.5)", StringComparison.Ordinal) &&
                   !m06.Contains("Batch 3", StringComparison.Ordinal) &&
                   m06.Contains("`patrols`", StringComparison.Ordinal) &&
                   m06.Contains("`late_war`", StringComparison.Ordinal) &&
                   m06.Contains("`operations`", StringComparison.Ordinal),
                "Manuals 03/04/06 must strip internal dev-stage labels and list military section targetIds.");

            // (c) Zero LegacyMercuryDb loading on live >=0.6.20 full prompt + all panels
            OfficialEnglishLocalization.ResetLegacyMercuryDbForTest();
            long accessesBefore = OfficialEnglishLocalization.LegacyMercuryDbAccessCount;
            var freshLive = BuildLive0620Era6View();
            var repo = new ManualRepository(Path.Combine(root, "manuals"));
            _ = TurnPromptAssembler.Assemble(freshLive, repo);
            foreach (string tab in new[] { "rules", "economy", "empire", "cities", "civics", "religion", "cultures", "research", "wonders", "deeds", "diplomacy", "minors", "trade", "military", "territories", "events", "notifications", "messages" })
                _ = EnginePanelInspector.InspectPanel(freshLive, tab, null);
            _ = EnginePanelInspector.InspectPanel(freshLive, "military", "air");
            _ = EnginePanelInspector.InspectPanel(freshLive, "civics", "all");
            Assert(!OfficialEnglishLocalization.IsLegacyMercuryDbLoaded &&
                   OfficialEnglishLocalization.LegacyMercuryDbAccessCount == accessesBefore,
                $"Live >=0.6.20 prompt + panels must NEVER load LegacyMercuryDb (loaded={OfficialEnglishLocalization.IsLegacyMercuryDbLoaded}, delta={OfficialEnglishLocalization.LegacyMercuryDbAccessCount - accessesBefore}).");

            // (d) Architectural line-cap invariant across all CliHost files (<=1,000 lines; Minor.cs <=975)
            foreach (string path in Directory.GetFiles(Path.Combine(root, "src", "HumankindArena.CliHost"), "*.cs", SearchOption.AllDirectories))
            {
                int lines = File.ReadAllLines(path).Length;
                int cap = Path.GetFileName(path).Equals("MilitaryAndDiplomacyPanels.Minor.cs", StringComparison.OrdinalIgnoreCase) ? 975 : 1000;
                Assert(lines <= cap, $"{Path.GetFileName(path)} exceeded line cap ({lines} > {cap}).");
            }
        });
    }
}
