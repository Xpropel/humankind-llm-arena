using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tests;

/// <summary>
/// MR03 verification suite:
/// 1) Expanded EmpireLiveRules DTO/extractor/panel (own-only, null-safe, zero LocalEmpire)
/// 2) rules:pollution trigger-disabled wording (ds1017_t356 UX #4, dynamic threshold)
/// 3) All 7 safe unconstructed Request* types and guards (incl. BOTH RequestDiplomaticAbility
///    engine bugs, foreign NarrativeEventGUID rejection, RequestAllTechnologies seat-forcing
///    &amp; ResearchVisibility FoW masking)
/// 4) ArenaMatchRunner split line-count check (&lt;= 650 lines per file)
/// </summary>
public static class MR03LiveRulesAndSevenRequestsTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindArena.sln")) ||
                Directory.Exists(Path.Combine(dir.FullName, "src", "HumankindLLMBridge")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root for MR03 tests.");
    }

    private static EmpireCompleteHumanView BuildViewerView(int seat = 0, int turn = 120, int frame = 500)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                GameId = "game-mr03",
                LoadId = "load-mr03",
                Turn = turn,
                SandboxFrame = frame,
                EmpireIndex = seat,
                EmpireGuid = 9000UL + (ulong)seat,
                IsAlive = true,
                NumberOfMajorEmpires = 4,
                BridgeVersion = "0.6.20",
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = seat, IsSelf = true },
                    new() { EmpireIndex = 1, IsSelf = false } // E1 met; E2, E3 unmet!
                },
                EndGame = new EndGameStatusDto
                {
                    IsEndless = false,
                    Conditions = new List<EndGameConditionDto>
                    {
                        new() { TypeName = "EmpireEliminated", IsEnabled = true },
                        new() { TypeName = "Pollution", IsEnabled = false }
                    }
                }
            },
            Economy = new EconomyAndResourcesState(),
            Diplomacy = new DiplomacyCompleteState
            {
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new() { OtherEmpireIndex = 1, DiplomaticState = "Peace" }
                }
            },
            Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 1001UL,
                    MainTerritoryIndex = 10,
                    Districts = new List<DistrictCompleteState> { new() { DistrictGuid = 2001UL } }
                }
            },
            Military = new MilitaryCompleteState
            {
                OwnArmies = new List<ArmyCompleteState>
                {
                    new() { ArmyGuid = 3001UL, OwnerEmpireIndex = seat }
                },
                VisibleForeignArmies = new List<ArmyCompleteState>
                {
                    new() { ArmyGuid = 4001UL, OwnerEmpireIndex = 1 }, // met major
                    new() { ArmyGuid = 4002UL, OwnerEmpireIndex = 2 }, // UNMET major (must fail!)
                    new() { ArmyGuid = 4003UL, OwnerEmpireIndex = 5 }  // minor faction (>= 4)
                }
            },
            Map = new MapVisionState
            {
                ExploredTerritories = new List<TerritoryCompleteState>
                {
                    new() { TerritoryIndex = 11, SettlementGuid = 5001UL, OwnerEmpireIndex = 1 }, // met
                    new() { TerritoryIndex = 12, SettlementGuid = 5002UL, OwnerEmpireIndex = 2 }  // unmet
                }
            },
            EventsAndNotifications = new EventsAndNotificationsState
            {
                HasPendingNarrativeChoice = true,
                PendingNarrativeEvents = new List<NarrativeEventDto>
                {
                    new()
                    {
                        EventGuid = 777UL,
                        DefinitionName = "NarrativeEvent_Test",
                        ViewerEmpireIndex = seat,
                        ObservedAtTurn = turn,
                        ObservedLoadId = "load-mr03",
                        TriggerTurn = turn,
                        LocalizationArgs = new List<string> { "AlphaCity" },
                        Choices = new()
                    }
                }
            }
        };
        return view;
    }

    private static NativeExtraQueryRequest BaseReq(EmpireCompleteHumanView view, string kind) => new()
    {
        Viewer = view.Meta.EmpireIndex,
        GameId = view.Meta.GameId,
        LoadId = view.Meta.LoadId,
        Turn = view.Meta.Turn,
        Kind = kind
    };

    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        run("MR03-1: Expanded EmpireLiveRules forwards P0/P1/P2 + Empire base internal fields + cooldowns/flags with strict seat isolation", () =>
        {
            string root = FindRepoRoot();
            string factsSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "EmpireLiveRulesFacts.cs"));
            Assert(!factsSrc.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase),
                "EmpireLiveRulesFacts.cs must never reference LocalEmpire.");
            Assert(factsSrc.Contains("bool Bound()", StringComparison.Ordinal) &&
                   factsSrc.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread", StringComparison.Ordinal) &&
                   factsSrc.Contains("AccessTools.Field(ownerType, name)", StringComparison.Ordinal),
                "EmpireLiveRulesFacts.cs must keep atomic Bound() seat check and reflect both Empire & MajorEmpire.");

            string[] requiredKeys =
            {
                "CityCap", "ExtensionCostCoef", "ChangeCapitalCooldown",
                "CityCountingTowardCap", "ExtraCityCount", "ConsecutiveTurnEndedWithExtraCities",
                "TechnologyCostReductionFactorByLeechedTechnology", "PrebuiltSiegeEngine",
                "AgentCountingTowardHardCap", "OverallQueuedAgent", "WonderCulturalThreshold",
                "ArmyMaximumSize", "ArmyReinforcementCap", "AirportUseOilPrerequisite",
                "BuyerLicenseCostReduction", "SellerLicenseCostReduction",
                "GameSpeedMultiplier", "InvertedGameSpeedMultiplier",
                "CultureAffinityCooldown", "TurnWhenLastCapitalChanged",
                "ExoticAbilityFlags", "MiscFlags"
            };
            foreach (string key in requiredKeys)
                Assert(factsSrc.Contains($"\"{key}\"", StringComparison.Ordinal),
                    $"EmpireLiveRulesFacts.cs missing expected field '{key}'.");

            var view = BuildViewerView();
            var live = new EmpireLiveRulesDto
            {
                GameId = view.Meta.GameId,
                LoadId = view.Meta.LoadId,
                Turn = view.Meta.Turn,
                EmpireIndex = view.Meta.EmpireIndex,
                SandboxFrame = view.Meta.SandboxFrame,
                GlobalEraIndex = 5,
                EvaluatedMultipliers = new()
                {
                    ["CityCap"] = 8m,
                    ["BonusPublicOrderOnSettlement"] = 0m,
                    ["StabilityImpactPerNonFollower"] = -2.5m,
                    ["PrebuiltSiegeEngine"] = null
                },
                ExtendedRules = new EmpireExtendedLiveRulesDto
                {
                    EmpireBaseProperties = new()
                    {
                        ["ArmyMaximumSize"] = 6m,
                        ["AirportUseOilPrerequisite"] = 1m,
                        ["BuyerLicenseCostReduction"] = -0.25m,
                        ["InvertedGameSpeedMultiplier"] = null
                    },
                    LiveCooldowns = new()
                    {
                        ["CultureAffinityCooldown"] = 0,
                        ["TurnWhenLastCapitalChanged"] = null
                    },
                    LiveFlags = new() { ["ExoticAbilityFlags"] = "None" },
                    BattleAutoDeployment = false
                }
            };

            string panel = CurrentRulesPanel.Format(view, null, live, "live");
            Assert(panel.Contains("## Match rules: live", StringComparison.Ordinal) &&
                   panel.Contains("ArmyMaximumSize: 6", StringComparison.Ordinal) &&
                   panel.Contains("AirportUseOilPrerequisite: 1", StringComparison.Ordinal) &&
                   panel.Contains("BuyerLicenseCostReduction: -0.25", StringComparison.Ordinal) &&
                   panel.Contains("InvertedGameSpeedMultiplier: unknown", StringComparison.Ordinal) &&
                   panel.Contains("BonusPublicOrderOnSettlement: 0", StringComparison.Ordinal) &&
                   panel.Contains("StabilityImpactPerNonFollower: -2.5", StringComparison.Ordinal) &&
                   panel.Contains("PrebuiltSiegeEngine: unknown", StringComparison.Ordinal) &&
                   panel.Contains("CultureAffinityCooldown: 0", StringComparison.Ordinal) &&
                   panel.Contains("TurnWhenLastCapitalChanged: unknown", StringComparison.Ordinal) &&
                   panel.Contains("BattleAutoDeployment: no", StringComparison.Ordinal),
                $"rules:live panel failed to preserve exact values vs null/unknown:\n{panel}");

            // Wrong seat must be rejected (fail-closed, zero cross-seat leak).
            var wrongSeat = new EmpireLiveRulesDto
            {
                GameId = view.Meta.GameId, LoadId = view.Meta.LoadId, Turn = view.Meta.Turn,
                EmpireIndex = 1, SandboxFrame = view.Meta.SandboxFrame,
                EvaluatedMultipliers = new() { ["PrebuiltSiegeEngine"] = 99m }
            };
            string leaked = CurrentRulesPanel.Format(view, null, wrongSeat, "live");
            Assert(!leaked.Contains("99", StringComparison.Ordinal) && leaked.Contains("unavailable", StringComparison.OrdinalIgnoreCase),
                $"Cross-seat EmpireLiveRulesDto leaked into rules:live:\n{leaked}");
        });

        run("MR03-2: rules:pollution clarifies TRIGGER DISABLED wording dynamically when EndGamePollutionThreshold is inactive", () =>
        {
            var view = BuildViewerView(turn: 356, frame: 9200);
            view.Economy.PollutionEnabled = false;
            view.Economy.GlobalPollutionStockExact = 35000m;
            view.Economy.GlobalEndGamePollutionThresholdExact = 30000m;
            view.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 356, SandboxFrame = 9200,
                ClimateAndTimeline = new ClimateAndTimelineDto
                {
                    IsPollutionDisabled = true, HasWorldPollutionStarted = true,
                    AtmospherePollutionLevel = 2, AtmospherePollutionLevelName = "High Pollution",
                    WorldAtmospherePollutionStockExact = 35000m,
                    EndGamePollutionThresholdExact = 30000m,
                    AtmospherePollutionTiers = new() { new() { Level = 2, LevelName = "High", ThresholdExact = 15000m } }
                }
            };

            string offlinePol = CurrentRulesPanel.Format(view, null, null, "pollution");
            Assert(offlinePol.Contains("EndGamePollutionThreshold=30000 (inactive)", StringComparison.Ordinal) &&
                   offlinePol.Contains("TRIGGER DISABLED / inactive under current match rules", StringComparison.Ordinal) &&
                   offlinePol.Contains("does NOT end game even though Global > 30000", StringComparison.Ordinal),
                $"Offline rules:pollution missing trigger-disabled wording:\n{offlinePol}");

            var rules = new MatchRulesSnapshotDto
            {
                GameId = view.Meta.GameId, LoadId = view.Meta.LoadId, ExtractedTurn = 356, SandboxFrame = 9200,
                PollutionAndClimate = new PollutionAndClimateRulesDto
                {
                    IsPollutionDisabled = true,
                    BaseEndGamePollutionThresholdExact = 20000m,
                    EffectiveEndGamePollutionThresholdExact = 30000m
                }
            };
            string livePol = CurrentRulesPanel.Format(view, rules, null, "pollution");
            Assert(livePol.Contains("EndGamePollutionThreshold=30000 (inactive)", StringComparison.Ordinal) &&
                   livePol.Contains("does NOT end game even though Global > 30000", StringComparison.Ordinal),
                $"Live rules:pollution missing trigger-disabled wording:\n{livePol}");

            // Below threshold -> must say "even if", never false "even though Global > 45000".
            view.LateSocietyEconomy.ClimateAndTimeline.EndGamePollutionThresholdExact = 45000m;
            view.Economy.GlobalEndGamePollutionThresholdExact = 45000m;
            string belowPol = CurrentRulesPanel.Format(view, null, null, "pollution");
            Assert(belowPol.Contains("EndGamePollutionThreshold=45000 (inactive)", StringComparison.Ordinal) &&
                   belowPol.Contains("does NOT end game even if Global > 45000", StringComparison.Ordinal),
                $"Below-threshold rules:pollution must dynamically emit 'even if Global > 45000':\n{belowPol}");
        });

        run("MR03-3: All 7 safe Request* guards enforce seat isolation, FoW privacy, and both RequestDiplomaticAbility engine-bug rejections", () =>
        {
            var view = BuildViewerView();

            // 1. constructible_effects
            var ceOk = BaseReq(view, NativeExtrasChecks.ConstructibleEffectsKind);
            ceOk.ConstructibleName = "Extension_Base_Science";
            ceOk.SettlementGuid = 1001UL;
            Assert(NativeExtrasChecks.CanQuery(view, ceOk), "Own settlement constructible_effects must be allowed.");
            var ceForeign = BaseReq(view, NativeExtrasChecks.ConstructibleEffectsKind);
            ceForeign.ConstructibleName = "Extension_Base_Science";
            ceForeign.SettlementGuid = 9999UL;
            Assert(!NativeExtrasChecks.CanQuery(view, ceForeign), "Foreign settlement constructible_effects must fail closed.");

            // 2. status_preview
            var spOk = BaseReq(view, NativeExtrasChecks.StatusPreviewKind);
            spOk.StatusDefinitionName = "Status_Test";
            spOk.StatusDuration = 5;
            Assert(NativeExtrasChecks.CanQuery(view, spOk), "Valid status_preview must be allowed.");
            spOk.StatusDuration = -1;
            Assert(!NativeExtrasChecks.CanQuery(view, spOk), "Negative status duration must fail closed.");
            spOk.StatusDuration = 1001;
            Assert(!NativeExtrasChecks.CanQuery(view, spOk), "Over-cap status duration must fail closed.");

            // 3. unlock_empire_bonus
            var ubOk = BaseReq(view, NativeExtrasChecks.UnlockEmpireBonusKind);
            ubOk.DescriptorName = "Descriptor_Test";
            Assert(NativeExtrasChecks.CanQuery(view, ubOk), "Valid unlock_empire_bonus must be allowed.");
            ubOk.DescriptorName = "   ";
            Assert(!NativeExtrasChecks.CanQuery(view, ubOk), "Blank descriptor must fail closed.");

            // 4. sim_event_effects (server-side source only, own narrative_event only)
            var seCivic = BaseReq(view, NativeExtrasChecks.SimEventEffectsKind);
            seCivic.SourceKind = "civic";
            seCivic.SourceKey = "Civic_Test";
            seCivic.ChoiceIndex = 0;
            Assert(NativeExtrasChecks.CanQuery(view, seCivic), "Civic sim_event_effects must be allowed.");
            var seRawBad = BaseReq(view, NativeExtrasChecks.SimEventEffectsKind);
            seRawBad.SourceKind = "raw_client_array";
            seRawBad.SourceKey = "evil";
            Assert(!NativeExtrasChecks.CanQuery(view, seRawBad), "Unlisted SourceKind must fail closed.");
            var seOwnEv = BaseReq(view, NativeExtrasChecks.SimEventEffectsKind);
            seOwnEv.SourceKind = "narrative_event";
            seOwnEv.SourceKey = "777";
            Assert(NativeExtrasChecks.CanQuery(view, seOwnEv), "Own narrative_event sim_event_effects must be allowed.");
            var seForeignEv = BaseReq(view, NativeExtrasChecks.SimEventEffectsKind);
            seForeignEv.SourceKind = "narrative_event";
            seForeignEv.SourceKey = "888";
            Assert(!NativeExtrasChecks.CanQuery(view, seForeignEv), "Foreign narrative_event sim_event_effects must fail closed.");

            // 5. all_technologies (seat forced + ResearchVisibility FoW check)
            var ttReq = BaseReq(view, NativeExtrasChecks.AllTechnologiesKind);
            Assert(NativeExtrasChecks.CanQuery(view, ttReq), "Own all_technologies query must be allowed.");
            var ttRespOk = new NativeExtraQueryResponse
            {
                Selection = ttReq, SandboxFrame = 500, Succeeded = true,
                AllTechnologies = new AllTechnologiesSnapshotDto
                {
                    GameId = "game-mr03", LoadId = "load-mr03", Turn = 120, EmpireIndex = 0, SandboxFrame = 500,
                    Technologies = new() { new() { DefinitionName = "Tech_A", OtherEmpireContributingFlag = 1 << 1 } } // E1 met
                }
            };
            Assert(NativeExtrasChecks.SafeResponse(view, view, ttReq, ttRespOk), "Met contributor bit must pass SafeResponse.");
            ttRespOk.AllTechnologies.EmpireIndex = 1;
            Assert(!NativeExtrasChecks.SafeResponse(view, view, ttReq, ttRespOk), "Wrong EmpireIndex tech tree must fail SafeResponse.");
            ttRespOk.AllTechnologies.EmpireIndex = 0;
            ttRespOk.AllTechnologies.Technologies[0].OtherEmpireContributingFlag = 1 << 2; // E2 unmet!
            Assert(!NativeExtrasChecks.SafeResponse(view, view, ttReq, ttRespOk), "Unmasked unmet contributor bit must fail SafeResponse.");
            ttRespOk.AllTechnologies.Technologies[0].OtherEmpireContributingFlag = null;
            ttRespOk.AllTechnologies.Technologies[0].HasUnidentifiedContributor = true;
            Assert(NativeExtrasChecks.SafeResponse(view, view, ttReq, ttRespOk), "Masked unmet contributor must pass SafeResponse.");

            // 6. diplomatic_ability_gate (ALL engine bugs!)
            foreach (int needWith in new[] { 3, 5, 6 }) // DestroyTrade, Siege, Trade
            {
                var negWith = BaseReq(view, NativeExtrasChecks.DiplomaticAbilityGateKind);
                negWith.AbilityType = needWith;
                negWith.WithEmpireIndex = -1;
                Assert(!NativeExtrasChecks.CanQuery(view, negWith), $"Ability {needWith} with WithEmpireIndex=-1 must be rejected (engine NRE guard).");
                negWith.WithEmpireIndex = null;
                Assert(!NativeExtrasChecks.CanQuery(view, negWith), $"Ability {needWith} with null WithEmpireIndex must be rejected.");
                negWith.WithEmpireIndex = 4; // non-MajorEmpire!
                Assert(!NativeExtrasChecks.CanQuery(view, negWith), $"Ability {needWith} with non-MajorEmpire WithEmpireIndex=4 must be rejected (silent-true bug guard).");
                negWith.WithEmpireIndex = 2; // unmet major!
                Assert(!NativeExtrasChecks.CanQuery(view, negWith), $"Ability {needWith} with unmet major E2 must be rejected.");
                negWith.WithEmpireIndex = 0; // self!
                Assert(!NativeExtrasChecks.CanQuery(view, negWith), $"Ability {needWith} with self seat must be rejected.");
                negWith.WithEmpireIndex = 1; // met major!
                Assert(NativeExtrasChecks.CanQuery(view, negWith), $"Ability {needWith} with met major E1 must be allowed.");
            }
            var unset = BaseReq(view, NativeExtrasChecks.DiplomaticAbilityGateKind);
            unset.AbilityType = 0;
            Assert(!NativeExtrasChecks.CanQuery(view, unset), "AbilityType=Unset(0) must be rejected.");
            var badViewer = BuildViewerView(seat: 4); // non-MajorEmpire viewer!
            var badViewerReq = BaseReq(badViewer, NativeExtrasChecks.DiplomaticAbilityGateKind);
            badViewerReq.AbilityType = 6;
            badViewerReq.WithEmpireIndex = 1;
            Assert(!NativeExtrasChecks.CanQuery(badViewer, badViewerReq), "Non-MajorEmpire viewer must be rejected (silent-true bug guard).");
            var atkFog = BaseReq(view, NativeExtrasChecks.DiplomaticAbilityGateKind);
            atkFog.AbilityType = 1;
            atkFog.TargetGuid = 4002UL; // unmet major army
            Assert(!NativeExtrasChecks.CanQuery(view, atkFog), "Attack gate on unmet major army must fail closed.");
            atkFog.TargetGuid = 99999UL; // fogged/absent
            Assert(!NativeExtrasChecks.CanQuery(view, atkFog), "Attack gate on fogged/unknown target must fail closed.");
            atkFog.TargetGuid = 4001UL; // visible met major army
            Assert(NativeExtrasChecks.CanQuery(view, atkFog), "Attack gate on visible met major army must be allowed.");
            atkFog.WithEmpireIndex = 5; // non-MajorEmpire optional WithEmpireIndex!
            Assert(!NativeExtrasChecks.CanQuery(view, atkFog), "Attack gate with non-MajorEmpire WithEmpireIndex must fail closed.");
            atkFog.WithEmpireIndex = null;
            atkFog.TargetGuid = 4003UL; // visible minor army
            Assert(NativeExtrasChecks.CanQuery(view, atkFog), "Attack gate on visible minor army must be allowed.");
            atkFog.TargetGuid = 5002UL; // unmet major territory settlement
            Assert(!NativeExtrasChecks.CanQuery(view, atkFog), "Attack gate on unmet major settlement must fail closed.");
            atkFog.TargetGuid = 5001UL; // met major territory settlement
            Assert(NativeExtrasChecks.CanQuery(view, atkFog), "Attack gate on met major settlement must be allowed.");

            // 7. narrative_event_params (foreign GUID rejected!)
            var npOk = BaseReq(view, NativeExtrasChecks.NarrativeEventParamsKind);
            npOk.NarrativeEventGuid = 777UL;
            Assert(NativeExtrasChecks.CanQuery(view, npOk), "Own pending narrative_event_params must be allowed.");
            var npForeign = BaseReq(view, NativeExtrasChecks.NarrativeEventParamsKind);
            npForeign.NarrativeEventGuid = 888UL;
            Assert(!NativeExtrasChecks.CanQuery(view, npForeign), "Foreign NarrativeEventGUID must be rejected.");
        });

        run("MR03-4: Bridge wires all 7 requests + tech-tree route, R52 32-entry invariant holds, and ArenaMatchRunner split <= 650 lines", () =>
        {
            string root = FindRepoRoot();
            Assert(EmpireNativeBreakdownPanels.AuditedNativeRequests.Count == 32,
                $"R52 AuditedNativeRequests must stay at 32, got {EmpireNativeBreakdownPanels.AuditedNativeRequests.Count}.");
            Assert(EmpireNativeBreakdownPanels.Mr03SafeNativeRequests.Count == 7 &&
                   EmpireNativeBreakdownPanels.Mr03SafeNativeRequests.Select(x => x.NativeRequestType).Distinct(StringComparer.Ordinal).Count() == 7,
                "Mr03SafeNativeRequests must list exactly 7 unique request types.");

            string mr03Src = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "Mr03NativeExtrasPreviews.cs"));
            Assert(!mr03Src.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase),
                "Mr03NativeExtrasPreviews.cs must never reference LocalEmpire.");
            foreach (var entry in EmpireNativeBreakdownPanels.Mr03SafeNativeRequests)
                Assert(mr03Src.Contains($"new {entry.NativeRequestType}", StringComparison.Ordinal),
                    $"Mr03NativeExtrasPreviews.cs must construct {entry.NativeRequestType}.");

            string httpSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "BridgeHttpServer.cs"));
            string workersSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "BridgeHttpServer.Workers.cs"));
            Assert(httpSrc.Contains("\"tech-tree\"", StringComparison.Ordinal) &&
                   workersSrc.Contains("HandleTechTree", StringComparison.Ordinal) &&
                   workersSrc.Contains("X-Arena-Game", StringComparison.Ordinal) &&
                   workersSrc.Contains("X-Arena-Session", StringComparison.Ordinal) &&
                   workersSrc.Contains("X-Arena-Turn", StringComparison.Ordinal) &&
                   workersSrc.Contains("/tech-tree", StringComparison.Ordinal),
                "BridgeHttpServer must expose pinned GET /api/v1/empires/{id}/tech-tree on heavy worker pool.");

            int runnerLines = File.ReadAllLines(Path.Combine(root, "src", "HumankindArena.Orchestrator", "ArenaMatchRunner.cs")).Length;
            int helpersLines = File.ReadAllLines(Path.Combine(root, "src", "HumankindArena.Orchestrator", "ArenaMatchRunner.Helpers.cs")).Length;
            Assert(runnerLines <= 650 && helpersLines <= 650,
                $"ArenaMatchRunner split must be <= 650 lines each (got {runnerLines} + {helpersLines}).");
        });
    }
}
