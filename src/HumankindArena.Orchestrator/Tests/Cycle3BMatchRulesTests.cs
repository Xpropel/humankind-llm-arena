using System.Net;
using System.Text;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunCycle3BMatchRulesTests(Action<string, Action> Run)
    {
        Run("Cycle3B: All 11 rules sections track live MatchRulesSnapshotDto + EmpireLiveRulesDto without hardcoded fallbacks", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.GameId = "game-live-3b";
            var rules = BuildSampleMatchRules("game-live-3b");
            var live = BuildSampleEmpireLiveRules("game-live-3b", view.Meta.EmpireIndex);

            string summary = CurrentRulesPanel.Format(view, rules, live, "summary");
            Assert(summary.Contains("Viewer Live Multipliers") &&
                   summary.Contains("ExtensionCostCoef: 1.375") &&
                   summary.Contains("BonusPublicOrderOnSettlement: 0") &&
                   summary.Contains("StabilityImpactPerNonFollower: -2.5") &&
                   summary.Contains("ChangeCapitalCooldown: unknown") &&
                   summary.Contains("GlobalEra=3") &&
                   summary.Contains("GrowthStockLimit=42.5") &&
                   summary.Contains("`speed_endgame`") && summary.Contains("`formulas`"),
                "Summary section missed live multipliers, zero/negative/unknown distinction, or section index.");

            string speed = CurrentRulesPanel.Format(view, rules, live, "speed_endgame");
            Assert(speed.Contains("BlitzSpeed") && speed.Contains("ProductionCostMultiplier: 0.67") &&
                   speed.Contains("TechnologyCostMultiplier: 0.72") && speed.Contains("GrowthGainMultiplier: 1.35") &&
                   speed.Contains("EscaladingThreshold: 14") && speed.Contains("EliminationCountdownDuration: 7") &&
                   speed.Contains("TurnLimit: 180") && speed.Contains("GameOption_Difficulty = Humankind"),
                "speed_endgame section did not forward all live speed multipliers, endgame, and session options.");

            string eras = CurrentRulesPanel.Format(view, rules, live, "eras_stars");
            Assert(eras.Contains("Timeline_Custom") && eras.Contains("GlobalEra: 3") &&
                   eras.Contains("StarsRequired=9") && eras.Contains("EraStar_Agrarian") &&
                   eras.Contains("MaxFame=350") && eras.Contains("HumanParam=0.85") &&
                   eras.Contains("Difficulty_Humankind"),
                "eras_stars section did not forward live era, star, catchup, and difficulty rules.");

            string stab = CurrentRulesPanel.Format(view, rules, live, "stability_revolution");
            Assert(stab.Contains("GrowthStockLimit: 42.5") && stab.Contains("ArmySettleCampInstantUnitCost: 2") &&
                   stab.Contains("PublicOrder_Mutinous [0..29]") && stab.Contains("Crisis=yes") &&
                   stab.Contains("Rev_Fast [ACTIVE]") && stab.Contains("PointThreshold=120") &&
                   stab.Contains("Stability>=10: -3/t") && stab.Contains("SpawnInterval=3..6t") &&
                   stab.Contains("PublicOrderThreshold=25") && stab.Contains("OverCityCap"),
                "stability_revolution section missed live growth limit, brackets, revolution steps, crisis, or base descriptors.");

            string pol = CurrentRulesPanel.Format(view, rules, live, "pollution");
            Assert(pol.Contains("Disabled: no") && pol.Contains("WorldSizeFactor: 1.75") &&
                   pol.Contains("effective=17500 (base=10000)") && pol.Contains("TopPolluterFameBonus=-500") &&
                   pol.Contains("Global Warming Tier 1"),
                "pollution section missed world-size scaling, top-polluter fame, or descriptors.");

            string combat = CurrentRulesPanel.Format(view, rules, live, "combat_siege_air");
            Assert(combat.Contains("CaptureSiegeWorksLimit: 65") && combat.Contains("NuclearStrikeTurnDelay: 2t") &&
                   combat.Contains("DamagedHealthRatio: 0.6") && combat.Contains("HeavilyDamagedHealthRatio: 0.25") &&
                   combat.Contains("MidBattleRetreatCombatStrengthMaximumShare: 0.45") &&
                   combat.Contains("GroundBattleArenaDepth") && combat.Contains("[1..4]->7") &&
                   combat.Contains("Level 2 (Vet_L2)") && combat.Contains("EntryCost=2.5") &&
                   combat.Contains("Fortified"),
                "combat_siege_air section missed battle tables, siege/nuke rules, veterancy, river costs, or combat statuses.");

            string diplo = CurrentRulesPanel.Format(view, rules, live, "diplomacy_war");
            Assert(diplo.Contains("DemandWarCost: 15") && diplo.Contains("CapturedCityTerritoryWarScoreValue: 35") &&
                   diplo.Contains("PriceForTerritory: 30") && diplo.Contains("MoneyPerWarScore: 8") &&
                   diplo.Contains("IsVassalizationDisabled: yes") && diplo.Contains("Badge_Traitor"),
                "diplomacy_war section missed war-score weights, vassalization toggle, or badge descriptors.");

            string cr = CurrentRulesPanel.Format(view, rules, live, "culture_religion");
            Assert(cr.Contains("TenetsAreExclusive: no") && cr.Contains("TechSaleCooldown=6t") &&
                   cr.Contains("Proximity_Close") && cr.Contains("FirstReligionPopThreshold=14") &&
                   cr.Contains("Tier 2 (TenetTier_2)"),
                "culture_religion section missed osmosis, proximity, belief spread, or tenet tiers.");

            string trade = CurrentRulesPanel.Format(view, rules, live, "trade_resources");
            Assert(trade.Contains("Salt (Res_Salt)") && trade.Contains("TradeBaseLicenceCost=125") &&
                   trade.Contains("LuxCat_Spices") && trade.Contains("+10 Stability empire-wide"),
                "trade_resources section missed resource licence costs or luxury/wondrous descriptors.");

            string minors = CurrentRulesPanel.Format(view, rules, live, "minors");
            Assert(minors.Contains("TotalMaxFactionCount: 9") && minors.Contains("MinorEra_Live3") &&
                   minors.Contains("PatronageBaseEraCost=180") && minors.Contains("BulkCap=45") &&
                   minors.Contains("Treaty HireArmy"),
                "minors section missed active live minor era, patronage groups, or treaties.");

            string formulasAll = CurrentRulesPanel.Format(view, rules, live, "formulas");
            string formulasFiltered = CurrentRulesPanel.Format(view, rules, live, "formulas:buyout");
            Assert(formulasAll.Contains("Showing 2 of 2") &&
                   formulasAll.Contains("`Rpn_ProductionBuyout` = `RemainingProduction ^ 1.15 * MajorEmpire.ProductionBuyoutCostMultiplier`") &&
                   formulasAll.Contains("`Rpn_TerritoryAttach` = `10 + 5 * TerritoryCount`") &&
                   formulasFiltered.Contains("Showing 1 of 2") && !formulasFiltered.Contains("Rpn_TerritoryAttach"),
                "formulas section did not render or filter live RPN formulas accurately.");

            // Dynamic mutation proof: changing rulebook fields immediately updates rendered output.
            rules.StabilityAndRevolution!.GrowthStockLimitExact = 99.75m;
            rules.GameSpeed!.ProductionCostMultiplier = 2.25m;
            rules.DiplomacyAndWarScore!.DemandWarCost = 33;
            rules.Formulas["Rpn_ProductionBuyout"].InfixFormula = "RemainingProduction * 4";
            Assert(CurrentRulesPanel.Format(view, rules, live, "stability_revolution").Contains("GrowthStockLimit: 99.75") &&
                   CurrentRulesPanel.Format(view, rules, live, "speed_endgame").Contains("ProductionCostMultiplier: 2.25") &&
                   CurrentRulesPanel.Format(view, rules, live, "diplomacy_war").Contains("DemandWarCost: 33") &&
                   CurrentRulesPanel.Format(view, rules, live, "formulas").Contains("RemainingProduction * 4"),
                "Mutating rulebook values did not propagate to rendered sections.");

            // Fail-closed seat/match isolation checks.
            var wrongSeatLive = BuildSampleEmpireLiveRules("game-live-3b", view.Meta.EmpireIndex + 1);
            Assert(!CurrentRulesPanel.Format(view, rules, wrongSeatLive, "summary").Contains("Viewer Live Multipliers"),
                "Cross-seat EmpireLiveRulesDto leaked into viewer summary.");
            var wrongMatchRules = BuildSampleMatchRules("other-game-id");
            Assert(CurrentRulesPanel.Format(view, wrongMatchRules, live, "speed_endgame").Contains("unavailable"),
                "Cross-match MatchRulesSnapshotDto leaked into viewer section.");
        });

        Run("Cycle3B: Graceful degradation when matchRules/liveRules are null and unknown section guidance", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.GameSpeedMultiplier = 0.75f;
            view.EraAndCulture.EraStarsRequired = 12;
            view.CultureAndCivics.EnactCivicInfluenceCost = 0;
            view.CultureAndCivics.EnactCivicInfluenceCostExact = 0m;
            view.Religion.FirstReligionPopulationThreshold = 16;

            string offlineSummary = CurrentRulesPanel.Format(view);
            Assert(offlineSummary.Contains("multiplier 0.75") && offlineSummary.Contains("required 12") &&
                   offlineSummary.Contains("Enact 0,") && offlineSummary.Contains("population threshold 16") &&
                   offlineSummary.Contains("`formulas`"),
                "Offline CurrentRulesPanel.Format(view) broke existing live view summary semantics.");

            string offlineDeep = CurrentRulesPanel.Format(view, null, null, "combat_siege_air");
            Assert(offlineDeep.Contains("unavailable") && !offlineDeep.Contains("50"),
                "Offline deep-dive section fabricated fallback numbers instead of reporting unavailable.");

            string unknownSec = CurrentRulesPanel.Format(view, null, null, "nonexistent_section");
            Assert(unknownSec.Contains("unknown section `nonexistent_section`") &&
                   unknownSec.Contains("`speed_endgame`") && unknownSec.Contains("`formulas`"),
                "Unknown section did not list valid rulebook sections.");

            view.UnavailableSections.Add("Economy");
            Assert(!CurrentRulesPanel.Format(view).Contains("Enact 0,"),
                "Unavailable sections failed to withhold unreliable economy quotes.");
        });

        Run("Cycle3B: InspectionAndMetaToolHandler routes view_panel(tab=rules) with fresh dynamic readings", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.GameId = "game-cache-3b";
            var rules = BuildSampleMatchRules("game-cache-3b");
            var live = BuildSampleEmpireLiveRules("game-cache-3b", view.Meta.EmpireIndex);

            int matchRulesHits = 0;
            int liveRulesHits = 0;
            var stub = new StubHttpHandler(req =>
            {
                string path = req.RequestUri?.AbsolutePath ?? "";
                if (path == "/api/v1/match-rules")
                {
                    matchRulesHits++;
                    return JsonResponse(rules);
                }
                if (path == $"/api/v1/empires/{view.Meta.EmpireIndex}/live-rules")
                {
                    liveRulesHits++;
                    return JsonResponse(live);
                }
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            using var http = new HttpClient(stub) { BaseAddress = new Uri("http://127.0.0.1:18765") };
            using var bridge = new BridgeApiClient(http);
            var handler = new InspectionAndMetaToolHandler();
            var ctx = new ToolSessionContext(view.Meta.Turn, view.Meta.EmpireIndex, new(), bridge, Batch2Manuals(), null!);

            var r1 = handler.ExecuteAsync(ctx, new(), TurnToolCatalog.AllSpecs["view_panel"],
                new() { ["tab"] = "rules", ["targetId"] = "speed_endgame" }, view, default).GetAwaiter().GetResult();
            var r2 = handler.ExecuteAsync(ctx, new(), TurnToolCatalog.AllSpecs["view_panel"],
                new() { ["tab"] = "rules", ["targetId"] = "formulas:buyout" }, view, default).GetAwaiter().GetResult();

            Assert(r1.Succeeded && r1.Feedback.Contains("BlitzSpeed") && r1.TargetKey == "rules:speed_endgame",
                "Handler did not render live speed_endgame section via bridge.");
            Assert(r2.Succeeded && r2.Feedback.Contains("Rpn_ProductionBuyout") && r2.TargetKey == "rules:formulas:buyout",
                "Handler did not render live filtered formulas section via bridge.");
            Assert(matchRulesHits == 2 && liveRulesHits == 2,
                $"Expected 2 fresh /match-rules fetches and 2 live /live-rules fetches (got {matchRulesHits}, {liveRulesHits}).");

            // Offline null bridge still succeeds gracefully.
            var offlineCtx = new ToolSessionContext(view.Meta.Turn, view.Meta.EmpireIndex, new(), null!, Batch2Manuals(), null!);
            var rOffline = handler.ExecuteAsync(offlineCtx, new(), TurnToolCatalog.AllSpecs["view_panel"],
                new() { ["tab"] = "rules" }, view, default).GetAwaiter().GetResult();
            Assert(rOffline.Succeeded && rOffline.Feedback.Contains("Current rules and prices"),
                "Offline handler view_panel(tab=rules) failed to degrade gracefully.");
        });

        Run("Cycle3B: Source hygiene — zero LocalEmpire in MatchRulesExtractor, GameId+DatabaseRevision caching, seat Bound()", () =>
        {
            string extMain = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "Extractors", "MatchRulesExtractor.cs"));
            string extFormulas = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "Extractors", "MatchRulesExtractor.Formulas.cs"));
            string liveFacts = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "HumankindLLMBridge", "Extractors", "EmpireLiveRulesFacts.cs"));
            string contracts = File.ReadAllText(Path.Combine(TestProjectRoot, "src", "HumankindArena.Contracts", "MatchRulesModels.cs"));

            Assert(!extMain.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                   !extFormulas.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                   !liveFacts.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase),
                "Forbidden LocalEmpire reference found in match-rules or live-rules extractors.");
            Assert(extMain.Contains("Databases.CurrentRevision") &&
                   extMain.Contains("_cachedGameId") &&
                   extMain.Contains("_cachedDbRevision") &&
                   extMain.Contains("MainThreadWork.TryRun"),
                "MatchRulesExtractor must run on main thread and cache by GameId + DatabaseRevision.");
            Assert(liveFacts.Contains("bool Bound()") &&
                   (liveFacts.Contains("MainThreadWork.TryRun") || liveFacts.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread")),
                "EmpireLiveRulesFacts must enforce seat Bound() on a synchronized thread.");
            Assert(!contracts.Contains("= -1") && !contracts.Contains("= true") && !contracts.Contains("= false"),
                "MatchRulesModels.cs must not hardcode synthetic scalar defaults.");
        });
    }

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
        public StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(_responder(request));
    }

    private static HttpResponseMessage JsonResponse<T>(T payload) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

    private static MatchRulesSnapshotDto BuildSampleMatchRules(string gameId) => new()
    {
        GameId = gameId,
        DatabaseRevision = 42,
        Language = "english",
        ExtractedTurn = 12,
        SandboxFrame = 900,
        VisibleSessionOptions = new() { ["GameOption_Difficulty"] = "Humankind" },
        GameSpeed = new()
        {
            DefinitionName = "GameSpeed_Blitz",
            LocalizedName = "BlitzSpeed",
            DefaultGameSpeedMultiplier = 0.67m,
            ProductionCostMultiplier = 0.67m,
            MoneyInstantCostMultiplier = 0.7m,
            InfluenceInstantCostMultiplier = 0.7m,
            PopulationInstantCostMultiplier = 0.8m,
            TechnologyCostMultiplier = 0.72m,
            EscaladingThreshold = 14,
            TreatyThreshold = 10,
            BadgeTimeoutDuration = 12,
            EraStarCatchupMultiplier = 0.8m,
            EraStarRewardProgressMultiplier = 1.2m,
            NarrativeEventDurationMultiplier = 0.67m,
            StatusDurationMultiplier = 0.67m,
            ArmyActionCutForestDurationFactor = 0.5m,
            EliminationCountdownDuration = 7,
            GrowthGainMultiplier = 1.35m,
            MinorLifeTimeMultiplierForPattern = 0.75m,
            MinorArmySpawnMultiplierForPattern = 0.85m,
            EndGameTurnLimitMultiplier = 0.6f,
            CalendarSpeedFactor = 1.5f,
            RevolutionReferenceName = "Rev_Fast",
            PollutionDefinitionName = "Pol_Fast"
        },
        TimelineAndEras = new()
        {
            TimelineDefinitionName = "Timeline_Custom",
            StartingEraIndex = 0,
            EndingEraIndex = 6,
            GlobalEraIndex = 2,
            Eras = new()
            {
                new() { DefinitionName = "Era1", LocalizedName = "Ancient", EraIndex = 1, EraStarsRequiredExact = 9m, TheoreticalTurnCount = 45, BaseGlobalEraThreshold = 2 }
            },
            EraStars = new()
            {
                new() { DefinitionName = "EraStar_Agrarian", GameplayOrientation = "Agrarian", EnableGameplayOrientationBonus = true, GameplayOrientationFactor = 1.5f, MaxFameRewardExact = 350m, LevelsCount = 3, Levels = new() { new() { LevelIndex = 1, UseCustomDelta = true, CustomDeltaExact = 5m } } }
            },
            EraStarCatchups = new()
            {
                new() { DefinitionName = "Catchup_Default", HumanParamExact = 0.85m, ThresholdRpnName = "Rpn_Catchup" }
            },
            GameDifficulties = new()
            {
                new() { DefinitionName = "Difficulty_Humankind", GameDifficulty = "Humankind", GameDifficultyType = "Hard", AiDescriptorNames = new() { "Desc_AI_Hard" } }
            }
        },
        EndGame = new()
        {
            DefinitionName = "EndGame_Standard",
            IsEndless = false,
            TurnLimit = 180,
            BlockContinueGame = false,
            Conditions = new() { new() { DefinitionName = "EndGameCondition_TurnLimit", TypeName = "TurnLimit", IsEnabled = true, TurnLimit = 180 } }
        },
        PollutionAndClimate = new()
        {
            PollutionDefinitionName = "Pol_Fast",
            IsPollutionDisabled = false,
            WorldSizeFactorExact = 1.75m,
            MajorEmpireCount = 6,
            BaseEndGamePollutionThresholdExact = 10000m,
            EffectiveEndGamePollutionThresholdExact = 17500m,
            AtmosphereTiers = new()
            {
                new() { LevelIndex = 1, BaseThresholdExact = 2000m, EffectiveThresholdExact = 3500m, StatusName = "Status_Warming1", LocalizedStatusName = "Global Warming Tier 1", FameBonusForTopPolluterExact = -500m, DescriptorLines = new() { "-10 Stability on all cities" } }
            }
        },
        StabilityAndRevolution = new()
        {
            GrowthStockLimitExact = 42.5m,
            ArmySettleCampInstantUnitCost = 2,
            SettlementPublicOrderBrackets = new()
            {
                new() { DefinitionName = "PublicOrder_Mutinous", RangeMin = 0, RangeMax = 29, RangeMinType = "Inclusive", RangeMaxType = "Inclusive", GenerateSettlementCrisis = true, DescriptorLines = new() { "Spawns rebels" } }
            },
            Revolutions = new()
            {
                new() { DefinitionName = "Rev_Fast", IsActiveForGameSpeed = true, RevolutionPointThreshold = 120, RevolutionDuration = 4, NumberOfTurnBeforeWarningRevolution = 3, RevolutionCivicPointPenalty = 2, PostRevolutionDuration = 8, Steps = new() { new() { StabilityMinimum = 10, RevolutionPointDelta = -3 } } }
            },
            CrisisSpawners = new()
            {
                new() { DefinitionName = "Crisis_Std", CrisisPublicOrderThreshold = 25, MinTimeBetweenCrisisArmySpawn = 3, MaxTimeBetweenCrisisArmySpawn = 6, MaximalCrisisTurnProgression = 10 }
            },
            BaseDescriptors = new() { ["OverCityCap (Desc_CityCap)"] = new() { "-10 Influence per excess city" } }
        },
        CombatSiegeAndNukes = new()
        {
            CaptureSiegeWorksLimit = 65,
            NuclearStrikeTurnDelay = 2,
            SentryWakeUpDistance = 1,
            DamagedHealthRatioExact = 0.6m,
            HeavilyDamagedHealthRatioExact = 0.25m,
            NavalHighLowRangeThreshold = 3,
            MidBattleRetreatCombatStrengthMaximumShare = 0.45f,
            ThirdPartyReinforcementJoinMaxTime = 2,
            ThirdPartyReinforcementMaxDistanceToBattle = 4,
            BattleConfigTables = new()
            {
                new() { Name = "GroundBattleArenaDepth", MinimumValue = 5, Ranges = new() { new() { RangeStart = 1, RangeEnd = 4, Value = 7 } } }
            },
            VeterancyLevels = new() { new() { DefinitionName = "Vet_L2", Level = 2, DescriptorLines = new() { "+2 Combat Strength" } } },
            Rivers = new() { new() { DefinitionName = "River_Std", RelatedMovementAbilities = "Ground", EntryMovementCostExact = 2.5m, FollowRiverMovementCostExact = 1m } },
            CombatStatusDescriptors = new() { ["Fortified (UnitStatus_Fortified)"] = new() { "+2 Combat Strength when defending" } }
        },
        DiplomacyAndWarScore = new()
        {
            DemandWarCost = 15,
            CapturedCityTerritoryWarScoreValue = 35,
            MoneyPerWarScore = 8,
            PriceForTerritory = 30,
            AllOutWarPenaltyNotificationReminderCycle = 5,
            IsVassalizationDisabled = true,
            SubmissionCostRpnName = "Rpn_Submission",
            Badges = new() { new() { DefinitionName = "Badge_Traitor", BadgeType = "Traitor", Levels = new() { new() { LevelIndex = 1, DescriptorName = "Desc_Traitor1", DescriptorLines = new() { "-2 War Support/turn" } } } } }
        },
        CultureAndReligion = new()
        {
            TenetsAreExclusive = false,
            IsBeliefPropagationEnabled = true,
            CulturalOsmosis = new() { new() { DefinitionName = "Osmosis_Std", ScienceToMoneyExact = 2.5m, TechnologyForSaleCooldown = 6, CivicsShakedownCooldown = 8 } },
            CulturalProximityBrackets = new() { new() { DefinitionName = "Proximity_Close", RangeMin = 0.5f, RangeMax = 1f, RangeMinType = "Inclusive", RangeMaxType = "Inclusive", EmbassyDescriptorLines = new() { "-15% treaty cost" } } },
            BeliefTypes = new() { new() { DefinitionName = "Religion_Std", IsReligious = true, PropagationPower = 1.2f, PropagationDistanceCutoff = 12f, FirstReligionPopulationThreshold = 14, ReformationDuration = 5 } },
            TenetTiers = new() { new() { DefinitionName = "TenetTier_2", Tier = 2, FollowersThresholdRpnName = "Rpn_TenetTier2" } }
        },
        TradeAndMinors = new()
        {
            GlobalMaxMinorFactionFactor = 1.1f,
            TotalMaxFactionCount = 9,
            MaxNumberOfFactionSpawnsPerTurn = 2,
            Resources = new() { new() { DefinitionName = "Res_Salt", LocalizedName = "Salt", ResourceType = "Salt", EraOfApparition = 1, NeedToBeUnlocked = false, TradeBaseLicenceCost = 125 } },
            LuxuryCategories = new() { new() { DefinitionName = "LuxCat_Spices", LocalizedName = "Spices", ResourceTypes = new() { "Salt" }, DescriptorLines = new() { "+4 Stability" }, WondrousDescriptorLines = new() { "+10 Stability empire-wide" } } },
            PatronageDefinitions = new()
            {
                new()
                {
                    DefinitionName = "Pat_Std",
                    NumberOfNonCenteredIdeologicalAxes = 2,
                    Groups = new() { new() { Index = 1, SwayBulkCap = 45, SwayShareCapExact = 0.5m, Permission = "Trade", CanAutomaticalyEnactTreatyLost = false } },
                    Treaties = new() { new() { DefinitionName = "Treaty_Hire", Treaty = "HireArmy", GroupIndex = 1, CostRpnName = "Rpn_Hire" } }
                }
            }
        },
        Formulas = new()
        {
            ["Rpn_ProductionBuyout"] = new() { Key = "Rpn_ProductionBuyout", Category = "Economy & Buyouts", InfixFormula = "RemainingProduction ^ 1.15 * MajorEmpire.ProductionBuyoutCostMultiplier", Variables = new() { "RemainingProduction", "MajorEmpire.ProductionBuyoutCostMultiplier" } },
            ["Rpn_TerritoryAttach"] = new() { Key = "Rpn_TerritoryAttach", Category = "Territory & Expansion", InfixFormula = "10 + 5 * TerritoryCount", Variables = new() { "TerritoryCount" } }
        }
    };

    private static EmpireLiveRulesDto BuildSampleEmpireLiveRules(string gameId, int seat) => new()
    {
        GameId = gameId,
        Turn = 12,
        EmpireIndex = seat,
        SandboxFrame = 905,
        GlobalEraIndex = 3,
        ActiveMinorEraRule = new() { DefinitionName = "MinorEra_Live3", EraIndex = 3, PatronageBaseEraCost = 180, MinorFactionStartingTurn = 15, MinorFactionDensity = 0.4f },
        EvaluatedMultipliers = new()
        {
            ["ExtensionCostCoef"] = 1.375m,
            ["BonusPublicOrderOnSettlement"] = 0m,
            ["StabilityImpactPerNonFollower"] = -2.5m,
            ["ChangeCapitalCooldown"] = null
        }
    };
}
