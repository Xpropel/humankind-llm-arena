using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Framework.Simulation;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Data.World;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;
using Math = System.Math;

namespace HumankindLLMBridge
{
    /// <summary>
    /// 100% public/global match rulebook extractor. Reads active match rules, multipliers, tables,
    /// descriptors, and live RPN formulas directly from HUMANKIND's Sandbox controllers and Databases
    /// on the Unity main thread. Caches static match tables by (GameId, SnapshotSyncHook.CacheKey,
    /// Databases.CurrentRevision, Language) and refreshes fast dynamic match fields on every call.
    /// Never accesses any viewer-private empire state.
    /// </summary>
    internal static partial class MatchRulesExtractor
    {
        private static readonly object CacheLock = new object();
        private static string _cachedGameId;
        private static string _cachedLoadKey;
        private static int? _cachedDbRevision;
        private static string _cachedLanguage;
        private static MatchRulesSnapshotDto _cachedSnapshot;

        static MatchRulesExtractor()
        {
            SnapshotSyncHook.SessionCleared += Reset;
        }

        internal static void Reset()
        {
            lock (CacheLock)
            {
                _cachedGameId = null;
                _cachedLoadKey = null;
                _cachedDbRevision = null;
                _cachedLanguage = null;
                _cachedSnapshot = null;
            }
        }

        private static readonly Type SandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly Type GameSpeedCtrlType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.GameSpeedController");
        private static readonly Type EndGameCtrlType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.EndGameController");
        private static readonly Type SimEndGameCondType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.EndGameCondition");
        private static readonly Type PollutionMgrType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.PollutionManager");
        private static readonly Type WorldAtmosphereType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.WorldAtmosphere");
        private static readonly Type DiploAncillaryType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticAncillary");
        private static readonly Type ReligionMgrType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ReligionManager");
        private static readonly Type MinorFactionMgrType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MinorFactionManager");
        private static readonly Type TimelineType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Timeline");
        private static readonly Type CultureMgrType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.CultureManager");
        private static readonly Type DeptInteriorType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfTheInterior");
        private static readonly Type DeptTreasuryType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfTheTreasury");
        private static readonly Type DeptCultureType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfCulture");
        private static readonly Type DeptDevelopmentType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfDevelopment");
        private static readonly Type DeptDefenseType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfDefense");
        private static readonly Type DiploStateWarType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticState_War");
        private static readonly Type DiploMoralType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticMoral");
        private static readonly Type DiploAmbassyType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticAmbassy");
        private static readonly Type DiploMoralHelperType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticMoralHelper");
        private static readonly Type PropDefAttrType = AccessTools.TypeByName("Amplitude.Framework.Simulation.Attributes.PropertyDefinitionAttribute");
        private static readonly Type DiploAbilityHelperType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticAbilityHelper");
        private static readonly Type DiploConsulatHelperType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticConsulatHelper");
        private static readonly Type BattleAbilityHelperType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BattleAbilityHelper");
        private static readonly Type DamageStructType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Damage");
        private static readonly Type SimBattleType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Battle");

        private static readonly FieldInfo FiSbGameSpeedCtrl = Field(SandboxType, "GameSpeedController");
        private static readonly FieldInfo FiSbEndGameCtrl = Field(SandboxType, "EndGameController");
        private static readonly FieldInfo FiSbPollutionMgr = Field(SandboxType, "PollutionManager");
        private static readonly FieldInfo FiSbDiploAncillary = Field(SandboxType, "DiplomaticAncillary");
        private static readonly FieldInfo FiSbReligionMgr = Field(SandboxType, "ReligionManager");
        private static readonly FieldInfo FiSbMinorFactionMgr = Field(SandboxType, "MinorFactionManager");
        private static readonly FieldInfo FiSbTimeline = Field(SandboxType, "Timeline");
        private static readonly FieldInfo FiSbCultureMgr = Field(SandboxType, "CultureManager");
        private static readonly FieldInfo FiSbFrame = Field(SandboxType, "Frame");

        private static readonly FieldInfo FiCurrentGameSpeedDef = Field(GameSpeedCtrlType, "CurrentGameSpeedDefinition");
        private static readonly FieldInfo FiEndGameTurnLimit = Field(EndGameCtrlType, "TurnLimit");
        private static readonly FieldInfo FiEndGameBlockContinue = Field(EndGameCtrlType, "BlockContinueGame");
        private static readonly FieldInfo FiEndGameDefinition = Field(EndGameCtrlType, "EndGameDefinition");
        private static readonly FieldInfo FiEndGameActivation = Field(EndGameCtrlType, "EndGameConditionActivation");
        private static readonly FieldInfo FiEndGameConditions = Field(EndGameCtrlType, "endGameConditions");
        private static readonly PropertyInfo PiSimEndGameCondType = Prop(SimEndGameCondType, "EndGameConditionType");

        private static readonly FieldInfo FiPollutionDef = Field(PollutionMgrType, "PollutionDefinition");
        private static readonly FieldInfo FiPollutionDisabled = Field(PollutionMgrType, "IsPollutionDisabled");
        private static readonly FieldInfo FiWorldAtmosphere = Field(PollutionMgrType, "WorldAtmosphere");
        private static readonly MethodInfo MiGetEndGamePollution = Method0(PollutionMgrType, "GetEndGamePollutionThreshold");
        private static readonly FieldInfo FiAtmoWorldSizeFactor = Field(WorldAtmosphereType, "WorldSizeFactor");
        private static readonly FieldInfo FiAtmoMajorEmpireCount = Field(WorldAtmosphereType, "MajorEmpireCount");

        private static readonly FieldInfo FiDemandWarCost = Field(DiploAncillaryType, "DemandWarCost");
        private static readonly FieldInfo FiCapturedCityTerrWarScore = Field(DiploAncillaryType, "CapturedCityTerritoryWarScoreValue");
        private static readonly FieldInfo FiMoneyPerWarScore = Field(DiploAncillaryType, "MoneyPerWarScore");
        private static readonly FieldInfo FiPriceForTerritory = Field(DiploAncillaryType, "PriceForTerritory");
        private static readonly FieldInfo FiAllOutWarReminder = Field(DiploAncillaryType, "AllOutWarPenaltyNotificationReminderCycle");
        private static readonly FieldInfo FiIsVassalizationDisabled = Field(DiploAncillaryType, "IsVassalizationDisabled");
        private static readonly FieldInfo FiSubmissionCostRpn = Field(DiploAncillaryType, "submissionCostRpn");
        private static readonly FieldInfo FiDescriptorPerDiploState = Field(DiploAncillaryType, "DescriptorNamePerDiplomaticState");
        private static readonly FieldInfo FiDefaultMoralValue = Field(DiploMoralType, "DefaultMoralValue");
        private static readonly FieldInfo FiMinMoralValue = Field(DiploMoralType, "MinMoralValue");
        private static readonly FieldInfo FiMaxMoralValue = Field(DiploMoralType, "MaxMoralValue");
        private static readonly FieldInfo FiPropDefBaseValue = Field(PropDefAttrType, "BaseValue");
        private static readonly FieldInfo FiFormalWarThreshold = Field(DiploAmbassyType, "DeclareFormalWarMoralThreshold");
        private static readonly FieldInfo FiSurpriseWarThreshold = Field(DiploAmbassyType, "DeclareSurpriseWarMoralThreshold");
        private static readonly FieldInfo FiLowMoralNotifyThreshold = Field(DiploAmbassyType, "LowMoralNotificationThreshold");
        private static readonly FieldInfo FiAllOutWarStabMult = Field(DiploAmbassyType, "AllOutWarStabilityPenaltyMultiplier");
        private static readonly FieldInfo FiWarScoreGlobalMult = Field(DiploAmbassyType, "WarScoreGlobalMultiplier");
        private static readonly FieldInfo FiWhitePeaceSaved = Field(DiploAmbassyType, "WhitePeaceWarScoreSaved");
        private static readonly FieldInfo FiWhitePeaceSavedWarmonger = Field(DiploAmbassyType, "WhitePeaceWarScoreSavedForWarmonger");
        private static readonly FieldInfo FiWhitePeaceSavedExpansionist = Field(DiploAmbassyType, "WhitePeaceWarScoreSavedForExpansionist");
        private static readonly FieldInfo[] DiploMoralBadgeRpnFields =
        {
            Field(DiploMoralHelperType, "moralLossOnRansackPerMonsterLevelRpn"),
            Field(DiploMoralHelperType, "moralGainOnRansackingPerMonsterLevelRpn"),
            Field(DiploMoralHelperType, "moralLossOnUnitKilledPerMonsterLevelRpn"),
            Field(DiploMoralHelperType, "moralGainOnKillingUnitPerMonsterLevelRpn"),
            Field(DiploMoralHelperType, "moralModifierOnBeingOccupiedFromWarriorBadge")
        };

        private static readonly FieldInfo FiTenetAreExclusive = Field(ReligionMgrType, "TenetAreExclusive");
        private static readonly PropertyInfo PiBeliefPropEnabled = Prop(ReligionMgrType, "IsBeliefPropagationEnabled");
        private static readonly FieldInfo FiMinorCurrentEraDef = Field(MinorFactionMgrType, "CurrentMinorFactionEraDefinition");
        private static readonly FieldInfo FiMinorEraDefsArray = Field(MinorFactionMgrType, "minorFactionEraDefinitions");
        private static readonly FieldInfo FiMinorMaxFactor = Field(MinorFactionMgrType, "GlobalMaxMinorFactionFactor");
        private static readonly FieldInfo FiMinorTotalMax = Field(MinorFactionMgrType, "TotalMaxFactionCount");
        private static readonly FieldInfo FiMinorMaxSpawnsPerTurn = Field(MinorFactionMgrType, "MaxNumberOfFactionSpawnsPerTurn");
        private static readonly FieldInfo FiDeptDevCulturalProximities = Field(DeptDevelopmentType, "culturalProximityDefinitions");
        private static readonly FieldInfo FiDiploAbilityFlagToCheck = Field(DiploAbilityHelperType, "FlagToCheck");
        private static readonly FieldInfo FiBattleDamageInterval = Field(BattleAbilityHelperType, "damageInterval");
        private static readonly FieldInfo FiDamageMin = Field(DamageStructType, "MinimumDamage");
        private static readonly FieldInfo FiDamageMax = Field(DamageStructType, "MaximumDamage");

        private static readonly FieldInfo FiTimelineDefName = Field(TimelineType, "TimelineDefinitionName");
        private static readonly FieldInfo FiTimelineStartEra = Field(TimelineType, "StartingEraIndex");
        private static readonly FieldInfo FiTimelineEndEra = Field(TimelineType, "EndingEraIndex");
        private static readonly MethodInfo MiTimelineGlobalEra = Method0(TimelineType, "GetGlobalEraIndex");
        private static readonly FieldInfo FiCultureOsmosisDef = Field(CultureMgrType, "CulturalOsmosisDefinition");

        private static readonly FieldInfo FiGrowthStockLimit = Field(DeptInteriorType, "GrowthStockLimit");
        private static readonly FieldInfo FiSettleCampUnitCost = Field(DeptInteriorType, "ArmySettleCampInstantUnitCost");
        private static readonly FieldInfo FiCaptureSiegeWorksLimit = Field(DeptDefenseType, "CaptureSiegeWorksLimit");
        private static readonly FieldInfo FiNuclearStrikeTurnDelay = Field(DeptDefenseType, "NuclearStrikeTurnDelay");
        private static readonly FieldInfo FiSentryWakeUpDistance = Field(DeptDefenseType, "SentryWakeUpDistance");
        private static readonly FieldInfo FiDamagedHealthRatio = Field(DeptDefenseType, "DamagedHealthRatio");
        private static readonly FieldInfo FiHeavilyDamagedHealthRatio = Field(DeptDefenseType, "HeavilyDamagedHealthRatio");
        private static readonly FieldInfo FiVeterancyLevelDefs = Field(DeptDefenseType, "VeterancyLevelDefinitions");

        private static readonly FieldInfo FiNavalRangeThreshold = Field(SimBattleType, "NavalHighLowRangeThreshold");
        private static readonly FieldInfo FiMidBattleRetreatShare = Field(SimBattleType, "MidBattleRetreatCombatStrengthMaximumShare");
        private static readonly FieldInfo FiThirdPartyJoinMaxTime = Field(SimBattleType, "ThirdPartyReinforcementJoinMaxTime");
        private static readonly FieldInfo FiThirdPartyMaxDist = Field(SimBattleType, "ThirdPartyReinforcementMaxDistanceToBattle");

        private static readonly string[] BattleConfigFieldNames =
        {
            "GroundBattleArenaDepthConfiguration", "GroundBattleArenaWidthConfiguration",
            "GroundDeploymentDepthConfiguration", "GroundDeploymentWidthConfiguration", "GroundBattleTurnCountConfiguration",
            "NavalHighRangeBattleArenaDepthConfiguration", "NavalHighRangeBattleArenaWidthConfiguration",
            "NavalHighRangeDeploymentDepthConfiguration", "NavalHighRangeDeploymentWidthConfiguration", "NavalHighRangeBattleTurnCountConfiguration",
            "NavalLowRangeBattleArenaDepthConfiguration", "NavalLowRangeBattleArenaWidthConfiguration",
            "NavalLowRangeDeploymentDepthConfiguration", "NavalLowRangeDeploymentWidthConfiguration", "NavalLowRangeBattleTurnCountConfiguration"
        };
        private static readonly FieldInfo[] BattleConfigFields = BattleConfigFieldNames.Select(n => Field(SimBattleType, n)).ToArray();

        private static FieldInfo Field(Type t, string name) => t != null ? AccessTools.Field(t, name) : null;
        private static PropertyInfo Prop(Type t, string name) => t != null ? AccessTools.Property(t, name) : null;
        private static MethodInfo Method0(Type t, string name) => t != null ? AccessTools.Method(t, name, Type.EmptyTypes) : null;
        private static int? ReadInt(FieldInfo fi, object obj) => fi != null && fi.GetValue(obj) is int v ? (int?)v : null;
        private static bool? ReadBool(FieldInfo fi, object obj) => fi != null && fi.GetValue(obj) is bool v ? (bool?)v : null;
        private static float? ReadFloat(FieldInfo fi, object obj) => fi != null && fi.GetValue(obj) is float v ? NativeValue.Reading(v) : null;
        private static decimal? ReadExact(FieldInfo fi, object obj) => fi != null && fi.GetValue(obj) is FixedPoint v ? NativeValue.Exact(v) : null;

        private static float? ReadPropertyBaseValue(FieldInfo fi)
        {
            if (fi == null || PropDefAttrType == null || FiPropDefBaseValue == null) return null;
            object[] attrs = fi.GetCustomAttributes(PropDefAttrType, false);
            if (attrs == null || attrs.Length == 0 || attrs[0] == null) return null;
            return FiPropDefBaseValue.GetValue(attrs[0]) is float v ? NativeValue.Reading(v) : null;
        }

        internal static MatchRulesSnapshotDto GetSnapshot()
        {
            if (!SandboxManager.IsStarted) return null;
            string gameId = SandboxAccess.GameId;
            if (string.IsNullOrEmpty(gameId)) return null;
            string loadKey = SnapshotSyncHook.CacheKey;
            if (string.IsNullOrEmpty(loadKey)) return null;
            int dbRev = Databases.CurrentRevision;
            string language = LocalizationResolver.GetCurrentLanguage() ?? string.Empty;

            MatchRulesSnapshotDto cached = null;
            lock (CacheLock)
            {
                if (_cachedSnapshot != null &&
                    string.Equals(_cachedGameId, gameId, StringComparison.Ordinal) &&
                    string.Equals(_cachedLoadKey, loadKey, StringComparison.Ordinal) &&
                    _cachedDbRevision.HasValue && _cachedDbRevision.Value == dbRev &&
                    string.Equals(_cachedLanguage, language, StringComparison.OrdinalIgnoreCase))
                    cached = _cachedSnapshot;
            }

            if (cached != null)
            {
                MatchRulesSnapshotDto refreshed = null;
                if (!MainThreadWork.TryRun(() => { refreshed = RefreshDynamicFieldsOnMainThread(cached, gameId, loadKey); },
                        MainThreadWork.DefaultTimeoutMs, out string refreshErr) || refreshed == null)
                {
                    if (!string.IsNullOrEmpty(refreshErr))
                        Plugin.Log?.LogWarning("[MatchRules] MainThread dynamic refresh unavailable: " + refreshErr);
                    return null;
                }
                return refreshed;
            }

            MatchRulesSnapshotDto built = null;
            if (!MainThreadWork.TryRun(() => { built = ExtractOnMainThread(gameId, loadKey); }, MainThreadWork.DefaultTimeoutMs, out string err) || built == null)
            {
                if (!string.IsNullOrEmpty(err))
                    Plugin.Log?.LogWarning("[MatchRules] MainThread extraction unavailable: " + err);
                return null;
            }

            string currentKey = SnapshotSyncHook.CacheKey;
            lock (CacheLock)
            {
                if (string.Equals(currentKey, loadKey, StringComparison.Ordinal))
                {
                    _cachedGameId = built.GameId;
                    _cachedLoadKey = loadKey;
                    _cachedDbRevision = built.DatabaseRevision;
                    _cachedLanguage = built.Language ?? string.Empty;
                    _cachedSnapshot = built;
                }
            }
            return built;
        }

        private static MatchRulesSnapshotDto RefreshDynamicFieldsOnMainThread(MatchRulesSnapshotDto cached, string expectedGameId, string expectedLoadKey)
        {
            if (!SandboxManager.IsStarted ||
                !string.Equals(SandboxAccess.GameId, expectedGameId, StringComparison.Ordinal) ||
                !string.Equals(SnapshotSyncHook.CacheKey, expectedLoadKey, StringComparison.Ordinal))
                return null;

            int? turn = AISnapshots.Game != null && AISnapshots.Game.Turn >= 0 ? (int?)AISnapshots.Game.Turn : null;
            int? frame = ReadSandboxFrame();
            int? globalEra = ReadLiveGlobalEraIndex();
            ReadLivePollutionDynamic(out decimal? worldSizeFactor, out int? majorCount, out decimal? effEndGamePol, out FixedPoint? worldSizeFp, out PollutionDefinition polDef);
            MinorEraRuleDto activeMinorEra = ReadLiveActiveMinorEraRule();

            var current = CloneWithDynamicFields(cached, turn, frame, globalEra, worldSizeFactor, majorCount, effEndGamePol, worldSizeFp, polDef, activeMinorEra, ConsulateFacts.Expansion());
            ExtractSessionOptions(current);
            return current;
        }

        private static MatchRulesSnapshotDto CloneWithDynamicFields(
            MatchRulesSnapshotDto src, int? turn, int? frame, int? globalEra,
            decimal? worldSizeFactor, int? majorCount, decimal? effEndGamePol, FixedPoint? worldSizeFp,
            PollutionDefinition polDef, MinorEraRuleDto activeMinorEra, bool? diplomacyExpansionActive)
        {
            TimelineAndErasRulesDto timeline = src.TimelineAndEras == null ? null : new TimelineAndErasRulesDto
            {
                TimelineDefinitionName = src.TimelineAndEras.TimelineDefinitionName, StartingEraIndex = src.TimelineAndEras.StartingEraIndex,
                EndingEraIndex = src.TimelineAndEras.EndingEraIndex, GlobalEraIndex = globalEra,
                Eras = src.TimelineAndEras.Eras, EraStars = src.TimelineAndEras.EraStars,
                EraStarCatchups = src.TimelineAndEras.EraStarCatchups, GameDifficulties = src.TimelineAndEras.GameDifficulties
            };

            PollutionAndClimateRulesDto pollution = null;
            if (src.PollutionAndClimate != null)
            {
                var p = src.PollutionAndClimate;
                var atmoTiers = p.AtmosphereTiers;
                if (worldSizeFp.HasValue && worldSizeFactor != p.WorldSizeFactorExact && polDef?.AtmospherePollution != null && atmoTiers != null)
                {
                    atmoTiers = new List<PollutionTierRuleDto>(p.AtmosphereTiers.Count);
                    for (int i = 0; i < p.AtmosphereTiers.Count; i++)
                    {
                        var t = p.AtmosphereTiers[i];
                        decimal? eff = i < polDef.AtmospherePollution.Length
                            ? NativeValue.Exact(polDef.GetAtmospherePollutionThresholdValue(i, worldSizeFp.Value)) : t.EffectiveThresholdExact;
                        atmoTiers.Add(new PollutionTierRuleDto
                        {
                            LevelIndex = t.LevelIndex, BaseThresholdExact = t.BaseThresholdExact, EffectiveThresholdExact = eff,
                            StatusName = t.StatusName, LocalizedStatusName = t.LocalizedStatusName,
                            FameBonusForTopPolluterExact = t.FameBonusForTopPolluterExact, DescriptorLines = t.DescriptorLines
                        });
                    }
                }
                pollution = new PollutionAndClimateRulesDto
                {
                    PollutionDefinitionName = p.PollutionDefinitionName, IsPollutionDisabled = p.IsPollutionDisabled,
                    BaseEndGamePollutionThresholdExact = p.BaseEndGamePollutionThresholdExact, EffectiveEndGamePollutionThresholdExact = effEndGamePol,
                    WorldSizeFactorExact = worldSizeFactor, MajorEmpireCount = majorCount, TerritoryTiers = p.TerritoryTiers, AtmosphereTiers = atmoTiers
                };
            }

            TradeAndMinorsRulesDto trade = src.TradeAndMinors == null ? null : new TradeAndMinorsRulesDto
            {
                Resources = src.TradeAndMinors.Resources, LuxuryCategories = src.TradeAndMinors.LuxuryCategories,
                PatronageDefinitions = src.TradeAndMinors.PatronageDefinitions, GlobalMaxMinorFactionFactor = src.TradeAndMinors.GlobalMaxMinorFactionFactor,
                TotalMaxFactionCount = src.TradeAndMinors.TotalMaxFactionCount, MaxNumberOfFactionSpawnsPerTurn = src.TradeAndMinors.MaxNumberOfFactionSpawnsPerTurn,
                ActiveMinorEraRule = activeMinorEra, MinorEraRules = src.TradeAndMinors.MinorEraRules
            };

            return new MatchRulesSnapshotDto
            {
                GameId = src.GameId, LoadId = src.LoadId, DatabaseRevision = src.DatabaseRevision, Language = src.Language, ExtractedTurn = turn, SandboxFrame = frame,
                DiplomacyExpansionActive = diplomacyExpansionActive,
                GameSpeed = src.GameSpeed, TimelineAndEras = timeline, EndGame = src.EndGame,
                PollutionAndClimate = pollution, StabilityAndRevolution = src.StabilityAndRevolution, CombatSiegeAndNukes = src.CombatSiegeAndNukes,
                DiplomacyAndWarScore = src.DiplomacyAndWarScore, CultureAndReligion = src.CultureAndReligion, TradeAndMinors = trade,
                Formulas = src.Formulas, RuleDescriptors = src.RuleDescriptors, Warnings = src.Warnings.Where(w => !w.StartsWith("SessionOptions.", StringComparison.Ordinal)).ToList()
            };
        }

        private static int? ReadLiveGlobalEraIndex()
        {
            try
            {
                object tl = FiSbTimeline?.GetValue(null);
                if (tl != null && MiTimelineGlobalEra?.Invoke(tl, null) is int gEra) return gEra;
                var gameData = UISnapshots.GameSnapshot?.PresentationData;
                if (gameData != null) return gameData.GlobalEraIndex;
            }
            catch { CaptureDiagnostics.Unavailable(); }
            return null;
        }

        private static void ReadLivePollutionDynamic(out decimal? worldSizeFactor, out int? majorCount, out decimal? effEndGamePol, out FixedPoint? worldSizeFp, out PollutionDefinition polDef)
        {
            worldSizeFactor = null; majorCount = null; effEndGamePol = null; worldSizeFp = null; polDef = null;
            try
            {
                object mgr = FiSbPollutionMgr?.GetValue(null);
                if (mgr == null) return;
                polDef = FiPollutionDef?.GetValue(mgr) as PollutionDefinition;
                if (MiGetEndGamePollution?.Invoke(mgr, null) is FixedPoint effLimit)
                    effEndGamePol = NativeValue.Exact(effLimit);
                object atmo = FiWorldAtmosphere?.GetValue(mgr);
                if (atmo != null)
                {
                    if (FiAtmoWorldSizeFactor?.GetValue(atmo) is EditableProperty wsProp)
                    {
                        worldSizeFp = wsProp.Value;
                        worldSizeFactor = NativeValue.Exact(wsProp.Value);
                    }
                    if (FiAtmoMajorEmpireCount?.GetValue(atmo) is Property cntProp && NativeValue.Exact(cntProp.Value) is decimal cnt)
                        majorCount = (int)Math.Round(cnt);
                }
            }
            catch { CaptureDiagnostics.Unavailable(); }
        }

        private static MinorEraRuleDto ReadLiveActiveMinorEraRule()
        {
            try
            {
                object minorMgr = FiSbMinorFactionMgr?.GetValue(null);
                if (minorMgr != null && FiMinorCurrentEraDef?.GetValue(minorMgr) is MinorFactionEraDefinition activeEra)
                    return BuildMinorEraRule(activeEra);
            }
            catch { CaptureDiagnostics.Unavailable(); }
            return null;
        }

        private static MatchRulesSnapshotDto ExtractOnMainThread(string expectedGameId, string expectedLoadKey)
        {
            if (!SandboxManager.IsStarted) return null;
            string liveGameId = SandboxAccess.GameId;
            if (string.IsNullOrEmpty(liveGameId) || !string.Equals(liveGameId, expectedGameId, StringComparison.Ordinal) ||
                !string.Equals(SnapshotSyncHook.CacheKey, expectedLoadKey, StringComparison.Ordinal))
                return null;

            var dto = new MatchRulesSnapshotDto
            {
                GameId = liveGameId, LoadId = SnapshotSyncHook.CurrentRulesLoadId,
                DatabaseRevision = Databases.CurrentRevision,
                Language = LocalizationResolver.GetCurrentLanguage() ?? string.Empty,
                ExtractedTurn = AISnapshots.Game != null && AISnapshots.Game.Turn >= 0 ? (int?)AISnapshots.Game.Turn : null,
                SandboxFrame = ReadSandboxFrame(),
                DiplomacyExpansionActive = ConsulateFacts.Expansion()
            };

            var referencedRpns = new HashSet<string>(StringComparer.Ordinal);
            ExtractSessionOptions(dto);
            GameSpeedDefinition speedDef = ExtractGameSpeed(dto);
            ExtractTimelineAndEras(dto, referencedRpns);
            ExtractEndGame(dto);
            ExtractPollution(dto);
            ExtractStabilityAndRevolution(dto, speedDef);
            ExtractCombatSiegeAndNukes(dto);
            ExtractDiplomacyAndWarScore(dto, referencedRpns);
            ExtractCultureAndReligion(dto, referencedRpns);
            ExtractTradeAndMinors(dto, referencedRpns);
            ExtractAllLiveRpnFormulas(dto, referencedRpns);
            if (!SandboxManager.IsStarted || !string.Equals(SandboxAccess.GameId, expectedGameId, StringComparison.Ordinal) ||
                !string.Equals(SnapshotSyncHook.CacheKey, expectedLoadKey, StringComparison.Ordinal))
                return null;
            return dto;
        }

        private static int? ReadSandboxFrame()
        {
            if (AISnapshots.Game != null && AISnapshots.Game.SandboxFrame >= 0) return AISnapshots.Game.SandboxFrame;
            if (FiSbFrame != null && FiSbFrame.GetValue(null) is int f && f >= 0) return f;
            return null;
        }

        private static GameSpeedDefinition ExtractGameSpeed(MatchRulesSnapshotDto dto)
        {
            GameSpeedDefinition def = null;
            try
            {
                object ctrl = FiSbGameSpeedCtrl?.GetValue(null);
                if (ctrl != null && FiCurrentGameSpeedDef != null)
                    def = FiCurrentGameSpeedDef.GetValue(ctrl) as GameSpeedDefinition;
                if (def == null)
                {
                    var gameData = UISnapshots.GameSnapshot?.PresentationData;
                    if (gameData != null && !StaticString.IsNullOrEmpty(gameData.GameSpeedDefinitionName))
                        Databases.GetDatabase<GameSpeedDefinition>(false)?.TryGetValue(gameData.GameSpeedDefinitionName, out def);
                }
            }
            catch (Exception ex) { dto.Warnings.Add("GameSpeed." + ex.GetType().Name); }

            if (def == null) { dto.Warnings.Add("GameSpeed.DefinitionUnavailable"); return null; }

            dto.GameSpeed = new GameSpeedRulesDto
            {
                DefinitionName = SafeStaticString(def.Name), LocalizedName = CleanRichText(LocalizationResolver.Localize(def.Name)),
                DefaultGameSpeedMultiplier = NativeValue.Exact(def.DefaultGameSpeedMultiplier), ProductionCostMultiplier = NativeValue.Exact(def.ProductionCostMultiplier),
                MoneyInstantCostMultiplier = NativeValue.Exact(def.MoneyInstantCostMultiplier), InfluenceInstantCostMultiplier = NativeValue.Exact(def.InfluenceInstantCostMultiplier),
                PopulationInstantCostMultiplier = NativeValue.Exact(def.PopulationInstantCostMultiplier), TechnologyCostMultiplier = NativeValue.Exact(def.TechnologyCostMultiplier),
                EscaladingThreshold = def.EscaladingThreshold, TreatyThreshold = def.TreatyThreshold, BadgeTimeoutDuration = def.BadgeTimeoutDuration,
                EraStarCatchupMultiplier = NativeValue.Exact(def.EraStarCatchupMultiplier), EraStarRewardProgressMultiplier = NativeValue.Exact(def.EraStarRewardProgressMultiplier),
                NarrativeEventDurationMultiplier = NativeValue.Exact(def.NarrativeEventDurationMultiplier), StatusDurationMultiplier = NativeValue.Exact(def.StatusDurationMultiplier),
                ArmyActionCutForestDurationFactor = NativeValue.Exact(def.ArmyActionCutForestDurationFactor), EliminationCountdownDuration = def.EliminationCountdownDuration,
                GrowthGainMultiplier = NativeValue.Exact(def.GrowthGainMultiplier), MinorLifeTimeMultiplierForPattern = NativeValue.Exact(def.MinorLifeTimeMultiplierForPattern),
                MinorArmySpawnMultiplierForPattern = NativeValue.Exact(def.MinorArmySpawnMultiplierForPattern), EndGameTurnLimitMultiplier = NativeValue.Reading(def.EndGameTurnLimitMultiplier),
                CalendarSpeedFactor = NativeValue.Reading(def.CalendarSpeedFactor), RevolutionReferenceName = SafeRefName(def.RevolutionReference), PollutionDefinitionName = SafeRefName(def.PollutionDefinition)
            };
            return def;
        }

        private static void ExtractTimelineAndEras(MatchRulesSnapshotDto dto, HashSet<string> referencedRpns)
        {
            var section = new TimelineAndErasRulesDto();
            try
            {
                object tl = FiSbTimeline?.GetValue(null);
                if (tl != null)
                {
                    if (FiTimelineDefName?.GetValue(tl) is StaticString tlName && !StaticString.IsNullOrEmpty(tlName))
                        section.TimelineDefinitionName = tlName.ToString();
                    section.StartingEraIndex = ReadInt(FiTimelineStartEra, tl);
                    section.EndingEraIndex = ReadInt(FiTimelineEndEra, tl);
                }
                section.GlobalEraIndex = ReadLiveGlobalEraIndex();

                // Only public global timeline fields from GameSnapshot.PresentationData.
                var gameData = UISnapshots.GameSnapshot?.PresentationData;
                if (gameData != null)
                {
                    if (string.IsNullOrEmpty(section.TimelineDefinitionName) && !StaticString.IsNullOrEmpty(gameData.TimelineDefinitionName))
                        section.TimelineDefinitionName = gameData.TimelineDefinitionName.ToString();
                    section.StartingEraIndex = section.StartingEraIndex ?? gameData.StartingEraIndex;
                    section.EndingEraIndex = section.EndingEraIndex ?? gameData.EndingEraIndex;
                }

                var eraDb = Databases.GetDatabase<EraDefinition>(false);
                if (eraDb != null)
                    foreach (var era in eraDb.GetValues().Where(e => e != null).OrderBy(e => e.EraIndex))
                    {
                        var eraDto = new EraRuleDto
                        {
                            DefinitionName = SafeStaticString(era.Name), LocalizedName = CleanRichText(LocalizationResolver.Localize(era.Name)),
                            EraIndex = era.EraIndex, TheoreticalTurnCount = era.TheoreticalTurnCount,
                            EraStarsRequiredExact = NativeValue.Exact(era.EraStarsCountEvolutionRequirement),
                            BaseGlobalEraThreshold = era.BaseGlobalEraThreshold,
                            CuriositySpawnRpnName = TrackRpn(SafeRefName(era.NumberOfCuriosityToSpawnRpnReference), referencedRpns)
                        };
                        if (ShouldWarnInvalidTheoreticalTurnCount(era.BaseGlobalEraThreshold, era.TheoreticalTurnCount))
                            dto.Warnings.Add("Era.InvalidTheoreticalTurnCount." + era.EraIndex.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        if (era.TechnologyCostRpnPerTier != null)
                            for (int i = 0; i < era.TechnologyCostRpnPerTier.Length; i++)
                            {
                                var item = era.TechnologyCostRpnPerTier[i];
                                string rpnName = TrackRpn(SafeRefName(item.TechnologyCostRpnReference), referencedRpns);
                                if (!string.IsNullOrEmpty(rpnName)) eraDto.TechnologyCostRpnPerTier[item.Tier.ToString()] = rpnName;
                            }
                        TranslateRefArray(dto, era.DescriptorReferences, eraDto.DescriptorNames, eraDto.DescriptorLines, "Era");
                        AddRefNames(era.UpgradeTraitsReferences, eraDto.UpgradeTraitNames);
                        section.Eras.Add(eraDto);
                    }

                var starDb = Databases.GetDatabase<EraStarDefinition>(false);
                if (starDb != null)
                    foreach (var star in starDb.GetValues().Where(s => s != null && !s.IsObsolete).OrderBy(s => SafeStaticString(s.Name), StringComparer.Ordinal))
                    {
                        decimal? maxFame = star.MaxFameReward.UseCustomGain
                            ? NativeValue.Exact(star.MaxFameReward.CustomGain)
                            : (star.MaxFameReward.DefinitionReference.GetDatatableElement<FameRewardDefinition>() is FameRewardDefinition frd ? NativeValue.Exact(frd.Gain) : (decimal?)null);
                        var starDto = new EraStarRuleDto
                        {
                            DefinitionName = SafeStaticString(star.Name), LocalizedName = CleanRichText(LocalizationResolver.Localize(star.Name)),
                            GameplayOrientation = star.GameplayOrientation.ToString(), GameplayOrientationFactor = NativeValue.Reading(star.GameplayOrientationFactor),
                            EnableGameplayOrientationBonus = star.EnableGameplayOrientationBonus, MaxFameRewardExact = maxFame,
                            BaseRpnName = TrackRpn(SafeRefName(star.BaseRpnDefinitionReference), referencedRpns),
                            LevelsCount = star.Levels != null ? (int?)star.Levels.Length : null
                        };
                        if (star.Levels != null)
                            for (int i = 0; i < star.Levels.Length; i++)
                            {
                                var lv = star.Levels[i];
                                starDto.Levels.Add(new EraStarLevelRuleDto
                                {
                                    LevelIndex = i + 1, UseCustomDelta = lv.UseCustomDelta,
                                    CustomDeltaExact = lv.UseCustomDelta ? NativeValue.Exact(lv.CustomDelta) : (decimal?)null,
                                    DeltaRpnName = TrackRpn(SafeRefName(lv.DeltaRpnDefinitionReference), referencedRpns)
                                });
                            }
                        section.EraStars.Add(starDto);
                    }

                var catchupDb = Databases.GetDatabase<EraStarCatchupDefinition>(false);
                if (catchupDb != null)
                    foreach (var cu in catchupDb.GetValues().Where(c => c != null))
                    {
                        var cuDto = new EraStarCatchupRuleDto
                        {
                            DefinitionName = SafeStaticString(cu.Name), HumanParamExact = NativeValue.Exact(cu.HumanParam),
                            ThresholdRpnName = TrackRpn(SafeRefName(cu.ThresholdRpnDefinitionReference), referencedRpns)
                        };
                        if (cu.AIDifficultyParams != null)
                            for (int i = 0; i < cu.AIDifficultyParams.Length; i++)
                                if (!string.IsNullOrEmpty(cu.AIDifficultyParams[i].ValueName))
                                    cuDto.AiDifficultyParams[cu.AIDifficultyParams[i].ValueName] = NativeValue.Exact(cu.AIDifficultyParams[i].Parameter);
                        section.EraStarCatchups.Add(cuDto);
                    }

                var diffDb = Databases.GetDatabase<GameDifficultyDefinition>(false);
                if (diffDb != null)
                    foreach (var diff in diffDb.GetValues().Where(d => d != null).OrderBy(d => (int)d.GameDifficulty))
                    {
                        var dDto = new GameDifficultyRuleDto
                        {
                            DefinitionName = SafeStaticString(diff.Name), GameDifficulty = diff.GameDifficulty.ToString(),
                            GameDifficultyType = diff.GameDifficultyType.ToString()
                        };
                        AddRefNames(diff.HumanPlayerDescriptors, dDto.HumanDescriptorNames);
                        AddRefNames(diff.AIPlayerDescriptors, dDto.AiDescriptorNames);
                        AddRefNames(diff.MinorEmpireDescriptors, dDto.MinorDescriptorNames);
                        section.GameDifficulties.Add(dDto);
                    }
            }
            catch (Exception ex) { dto.Warnings.Add("TimelineAndEras." + ex.GetType().Name); }
            dto.TimelineAndEras = section;
        }

        // [ERRATA-2 / B10] ComputeEraStarRewards skips division (keeps V_0 = 1.0f) when BaseGlobalEraThreshold <= 0;
        // div-by-zero (Infinity clamped to 1.0f) only occurs when BaseGlobalEraThreshold > 0 && TheoreticalTurnCount <= 0.
        // [ERRATA-3] Native CurrentReward is FixedPoint.Round'd before multiplying by (1 + FameGainBonus) without re-rounding.
        internal static bool ShouldWarnInvalidTheoreticalTurnCount(int baseGlobalEraThreshold, int theoreticalTurnCount)
            => baseGlobalEraThreshold > 0 && theoreticalTurnCount <= 0;

        private static void ExtractEndGame(MatchRulesSnapshotDto dto)
        {
            var section = new EndGameRulesDto();
            try
            {
                object ctrl = FiSbEndGameCtrl?.GetValue(null);
                if (ctrl == null) { dto.Warnings.Add("EndGame.ControllerUnavailable"); dto.EndGame = section; return; }

                var def = FiEndGameDefinition?.GetValue(ctrl) as EndGameDefinition;
                if (def != null) { section.DefinitionName = SafeStaticString(def.Name); section.IsEndless = def.IsEndless; }
                int? tl = ReadInt(FiEndGameTurnLimit, ctrl);
                // Do not assign the controller clock until a matching active public rule was read.
                section.BlockContinueGame = ReadBool(FiEndGameBlockContinue, ctrl);

                bool[] activation = FiEndGameActivation?.GetValue(ctrl) as bool[];
                Array simConds = FiEndGameConditions?.GetValue(ctrl) as Array;
                if (def?.EndGameConditions != null)
                {
                    for (int i = 0; i < def.EndGameConditions.Length; i++)
                    {
                        var condData = def.EndGameConditions[i];
                        if (condData == null || condData.Hidden) continue;

                        string typeName = null;
                        if (simConds != null && i < simConds.Length && PiSimEndGameCondType != null &&
                            simConds.GetValue(i) is object simCond && PiSimEndGameCondType.GetValue(simCond, null) is EndGameConditionType ct)
                            typeName = ct.ToString();
                        if (string.IsNullOrEmpty(typeName))
                            typeName = condData.GetType().Name.Replace("EndGameCondition_", string.Empty);

                        var cDto = new EndGameConditionRuleDto
                        {
                            DefinitionName = condData.GetType().Name,
                            TypeName = typeName,
                            IsEnabled = activation != null && i < activation.Length ? (bool?)activation[i] : null
                        };
                        if (condData is EndGameCondition_TurnLimit cTurn)
                            cDto.TurnLimit = cTurn.TurnLimit > 0 && cTurn.TurnLimit < int.MaxValue ? (int?)cTurn.TurnLimit : null;
                        else if (condData is EndGameCondition_EraLimit cEra)
                        {
                            var eraEl = cEra.EndingEraReference.GetDatatableElement<EraDefinition>();
                            if (eraEl != null) cDto.EraLimit = eraEl.EraIndex;
                            cDto.EraLimitTrigger = cEra.Trigger.ToString();
                            cDto.EraStarLevelThresholdByCategory = cEra.EraStarLevelThresholdByCategory;
                            cDto.OptionalTurnBeforeTrigger = cEra.OptionalTurnBeforeTrigger;
                        }
                        else if (condData is EndGameCondition_Pollution cPol)
                            cDto.FirstNotificationPollutionDeltaExact = NativeValue.Exact(cPol.FirstNotificationPollutionDelta);
                        else if (condData is EndGameCondition_ValueTreshold cVal)
                        {
                            cDto.ValueThresholdExact = NativeValue.Exact(cVal.Value);
                            cDto.ThresholdType = cVal.TresholdType.ToString();
                        }
                        else if (condData is EndGameCondition_EndGameResearchesDone cTech)
                            AddRefNames(cTech.Technologies, cDto.EndGameTechNames);

                        section.Conditions.Add(cDto);
                    }
                }
                if (tl>0 && tl<int.MaxValue && section.IsEndless!=true &&
                    section.Conditions.Exists(r=>r.IsEnabled==true && r.TypeName==nameof(EndGameConditionType.TurnLimit)))
                    section.TurnLimit=tl;
                AppendEndGameBugWarnings(dto, section);
            }
            catch (Exception ex) { dto.Warnings.Add("EndGame." + ex.GetType().Name); }
            dto.EndGame = section;
        }

        private static void ExtractPollution(MatchRulesSnapshotDto dto)
        {
            var section = new PollutionAndClimateRulesDto();
            try
            {
                object mgr = FiSbPollutionMgr?.GetValue(null);
                if (mgr == null) { dto.Warnings.Add("Pollution.ManagerUnavailable"); dto.PollutionAndClimate = section; return; }

                section.IsPollutionDisabled = ReadBool(FiPollutionDisabled, mgr);
                ReadLivePollutionDynamic(out decimal? worldSizeFactor, out int? majorCount, out decimal? effEndGamePol, out FixedPoint? worldSizeFp, out PollutionDefinition polDef);
                section.EffectiveEndGamePollutionThresholdExact = effEndGamePol;
                section.WorldSizeFactorExact = worldSizeFactor;
                section.MajorEmpireCount = majorCount;

                if (polDef != null)
                {
                    section.PollutionDefinitionName = SafeStaticString(polDef.Name);
                    section.BaseEndGamePollutionThresholdExact = NativeValue.Exact(polDef.EndGamePollutionThreshold);
                    if (polDef.TerritoryPollution != null)
                        for (int i = 0; i < polDef.TerritoryPollution.Length; i++)
                            section.TerritoryTiers.Add(BuildPollutionTier(dto, i, polDef.TerritoryPollution[i], polDef.GetTerritoryPollutionThresholdValue(i)));
                    if (polDef.AtmospherePollution != null)
                        for (int i = 0; i < polDef.AtmospherePollution.Length; i++)
                            section.AtmosphereTiers.Add(BuildPollutionTier(dto, i, polDef.AtmospherePollution[i],
                                worldSizeFp.HasValue ? (FixedPoint?)polDef.GetAtmospherePollutionThresholdValue(i, worldSizeFp.Value) : null));
                }
            }
            catch (Exception ex) { dto.Warnings.Add("Pollution." + ex.GetType().Name); }
            dto.PollutionAndClimate = section;
        }

        private static PollutionTierRuleDto BuildPollutionTier(MatchRulesSnapshotDto dto, int idx, PollutionDefinition.PollutionLevel lv, FixedPoint? effectiveFp)
        {
            string statusName = SafeRefName(lv.Status);
            var tier = new PollutionTierRuleDto
            {
                LevelIndex = idx,
                BaseThresholdExact = NativeValue.Exact(lv.Threshold),
                EffectiveThresholdExact = effectiveFp.HasValue ? NativeValue.Exact(effectiveFp.Value) : null,
                StatusName = statusName,
                LocalizedStatusName = !string.IsNullOrEmpty(statusName) ? CleanRichText(LocalizationResolver.Localize(lv.Status.ElementName)) : null,
                FameBonusForTopPolluterExact = NativeValue.Exact(lv.FameBonusForTopPolluter)
            };
            if (!string.IsNullOrEmpty(statusName))
                tier.DescriptorLines.AddRange(TranslateStatusDescriptor(dto, lv.Status.ElementName, "Pollution"));
            return tier;
        }

        private static void ExtractStabilityAndRevolution(MatchRulesSnapshotDto dto, GameSpeedDefinition speedDef)
        {
            var section = new StabilityAndRevolutionRulesDto
            {
                GrowthStockLimitExact = ReadExact(FiGrowthStockLimit, null),
                ArmySettleCampInstantUnitCost = ReadInt(FiSettleCampUnitCost, null)
            };
            try
            {
                var poDb = Databases.GetDatabase<PublicOrderEffectDefinition>(false);
                if (poDb != null)
                    foreach (var po in poDb.GetValues().Where(x => x != null).OrderBy(x => x.PublicOrderRangeMin))
                    {
                        var b = new StabilityBracketRuleDto
                        {
                            DefinitionName = SafeStaticString(po.Name), RangeMin = po.PublicOrderRangeMin, RangeMax = po.PublicOrderRangeMax,
                            RangeMinType = po.RangeMinType.ToString(), RangeMaxType = po.RangeMaxType.ToString(), GenerateSettlementCrisis = po.GenerateSettlementCrisis
                        };
                        TranslateRefArray(dto, po.DescriptorReferences, b.DescriptorNames, b.DescriptorLines, "Stability");
                        section.SettlementPublicOrderBrackets.Add(b);
                    }

                var stabDb = Databases.GetDatabase<EmpireStabilityDefinition>(false);
                if (stabDb != null)
                    foreach (var st in stabDb.GetValues().Where(x => x != null).OrderBy(x => x.RangeMin))
                    {
                        var b = new StabilityBracketRuleDto
                        {
                            DefinitionName = SafeStaticString(st.Name), RangeMin = st.RangeMin, RangeMax = st.RangeMax,
                            RangeMinType = st.RangeMinType.ToString(), RangeMaxType = st.RangeMaxType.ToString()
                        };
                        TranslateRefArray(dto, st.DescriptorReferences, b.DescriptorNames, b.DescriptorLines, "Stability");
                        section.EmpireStabilityBrackets.Add(b);
                    }

                string activeRevName = speedDef != null ? SafeRefName(speedDef.RevolutionReference) : null;
                var revDb = Databases.GetDatabase<RevolutionDefinition>(false);
                if (revDb != null)
                    foreach (var rev in revDb.GetValues().Where(x => x != null).OrderBy(x => SafeStaticString(x.Name), StringComparer.Ordinal))
                    {
                        string rname = SafeStaticString(rev.Name);
                        string revDesc = SafeRefName(rev.RevolutionEffectDescriptor);
                        string postDesc = SafeRefName(rev.PostRevolutionDescriptor);
                        var rDto = new RevolutionRuleDto
                        {
                            DefinitionName = rname,
                            IsActiveForGameSpeed = !string.IsNullOrEmpty(activeRevName) ? (bool?)string.Equals(rname, activeRevName, StringComparison.Ordinal) : null,
                            RevolutionPointThreshold = rev.RevolutionPointThreshold, RevolutionDuration = rev.RevolutionDuration,
                            RevolutionCivicPointPenalty = rev.RevolutionCivicPointPenalty, NumberOfTurnBeforeWarningRevolution = rev.NumberOfTurnBeforeWarningRevolution,
                            PostRevolutionDuration = rev.PostRevolutionDuration, RevolutionEffectDescriptorName = revDesc, PostRevolutionDescriptorName = postDesc
                        };
                        if (!string.IsNullOrEmpty(revDesc)) rDto.RevolutionEffectLines.AddRange(TranslateAndRecordDescriptor(dto, revDesc, "Revolution"));
                        if (!string.IsNullOrEmpty(postDesc)) rDto.PostRevolutionLines.AddRange(TranslateAndRecordDescriptor(dto, postDesc, "Revolution"));
                        if (rev.StabilityPointRevolutionSteps != null)
                            for (int i = 0; i < rev.StabilityPointRevolutionSteps.Length; i++)
                                rDto.Steps.Add(new RevolutionStepRuleDto { StabilityMinimum = rev.StabilityPointRevolutionSteps[i].StabilityMinimum, RevolutionPointDelta = rev.StabilityPointRevolutionSteps[i].RevolutionPointDelta });
                        section.Revolutions.Add(rDto);
                    }

                var crisisByName = new Dictionary<string, CrisisSpawnerDefinition>(StringComparer.Ordinal);
                var spawners = Databases.GetDatabase<MinorFactionSpawnerDefinition>(false)?.GetValues();
                if (spawners != null)
                    for (int i = 0; i < spawners.Length; i++)
                        if (spawners[i] is CrisisSpawnerDefinition csd && SafeStaticString(csd.Name) is string cName && !crisisByName.ContainsKey(cName))
                            crisisByName[cName] = csd;
                var directCrises = Databases.GetDatabase<CrisisSpawnerDefinition>(false)?.GetValues();
                if (directCrises != null)
                    for (int i = 0; i < directCrises.Length; i++)
                        if (directCrises[i] != null && SafeStaticString(directCrises[i].Name) is string cName && !crisisByName.ContainsKey(cName))
                            crisisByName[cName] = directCrises[i];
                if (crisisByName.Count == 0)
                    foreach (var me in EnumerateLiveMinorFactionEras())
                        if (SafeGetCrisisSpawner(me) is CrisisSpawnerDefinition csd && SafeStaticString(csd.Name) is string cName && !crisisByName.ContainsKey(cName))
                            crisisByName[cName] = csd;
                foreach (var cr in crisisByName.Values.OrderBy(x => SafeStaticString(x.Name), StringComparer.Ordinal))
                    section.CrisisSpawners.Add(new CrisisSpawnerRuleDto
                    {
                        DefinitionName = SafeStaticString(cr.Name), CrisisPublicOrderThreshold = cr.CrisisPublicOrderThreshold,
                        MinTimeBetweenCrisisArmySpawn = cr.MinTimeBetweenCrisisArmySpawn, MaxTimeBetweenCrisisArmySpawn = cr.MaxTimeBetweenCrisisArmySpawn,
                        MaximalCrisisTurnProgression = cr.MaximalCrisisTurnProgression
                    });

                AddStaticDescriptor(dto, section.BaseDescriptors, DeptInteriorType, "settlementDescriptorName", "SettlementBase");
                AddStaticDescriptor(dto, section.BaseDescriptors, DeptInteriorType, "campDescriptorName", "OutpostBase");
                AddStaticDescriptor(dto, section.BaseDescriptors, DeptInteriorType, "cityDescriptorName", "CityBase");
                AddStaticDescriptor(dto, section.BaseDescriptors, DeptInteriorType, "capitalDescriptorName", "CapitalBase");
                AddStaticDescriptor(dto, section.BaseDescriptors, DeptInteriorType, "overpopulatedDescriptorName", "Overpopulated");
                AddStaticDescriptor(dto, section.BaseDescriptors, DeptCultureType, "IllegitimacyDescriptorName", "OverCityCap");
                AddStaticDescriptor(dto, section.BaseDescriptors, DeptTreasuryType, "bankruptDescriptorName", "Bankrupt");
                AddStaticDescriptor(dto, section.BaseDescriptors, DeptInteriorType, "tradeRoadGainDescriptorName", "TradeRoadGain");
            }
            catch (Exception ex) { dto.Warnings.Add("StabilityAndRevolution." + ex.GetType().Name); }
            dto.StabilityAndRevolution = section;
        }

        private static void ExtractCombatSiegeAndNukes(MatchRulesSnapshotDto dto)
        {
            var section = new CombatSiegeAndNukesRulesDto
            {
                CaptureSiegeWorksLimit = ReadInt(FiCaptureSiegeWorksLimit, null), NuclearStrikeTurnDelay = ReadInt(FiNuclearStrikeTurnDelay, null),
                SentryWakeUpDistance = ReadInt(FiSentryWakeUpDistance, null), DamagedHealthRatioExact = ReadExact(FiDamagedHealthRatio, null),
                HeavilyDamagedHealthRatioExact = ReadExact(FiHeavilyDamagedHealthRatio, null), NavalHighLowRangeThreshold = ReadInt(FiNavalRangeThreshold, null),
                MidBattleRetreatCombatStrengthMaximumShare = ReadFloat(FiMidBattleRetreatShare, null), ThirdPartyReinforcementJoinMaxTime = ReadInt(FiThirdPartyJoinMaxTime, null),
                ThirdPartyReinforcementMaxDistanceToBattle = ReadInt(FiThirdPartyMaxDist, null)
            };
            try
            {
                var addedBattleConfigs = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < BattleConfigFields.Length; i++)
                    if (BattleConfigFields[i]?.GetValue(null) is BattleConfigurationDefinition cfg)
                    {
                        string name = SafeStaticString(cfg.Name) ?? BattleConfigFieldNames[i];
                        if (addedBattleConfigs.Add(name)) section.BattleConfigTables.Add(BuildBattleConfigTable(name, cfg));
                    }
                var battleCfgDb = Databases.GetDatabase<BattleConfigurationDefinition>(false);
                if (battleCfgDb != null)
                    foreach (var cfg in battleCfgDb.GetValues().Where(x => x != null).OrderBy(x => SafeStaticString(x.Name), StringComparer.Ordinal))
                        if (SafeStaticString(cfg.Name) is string name && addedBattleConfigs.Add(name))
                            section.BattleConfigTables.Add(BuildBattleConfigTable(name, cfg));

                VeterancyLevelDefinition[] vetDefs = FiVeterancyLevelDefs?.GetValue(null) as VeterancyLevelDefinition[];
                if (vetDefs == null || vetDefs.Length == 0) vetDefs = Databases.GetDatabase<VeterancyLevelDefinition>(false)?.GetValues();
                if (vetDefs != null)
                    foreach (var v in vetDefs.Where(x => x != null).OrderBy(x => x.Level))
                    {
                        var vDto = new VeterancyLevelRuleDto { DefinitionName = SafeStaticString(v.Name), Level = v.Level };
                        TranslateRefArray(dto, v.DescriptorsToApply, vDto.DescriptorNames, vDto.DescriptorLines, "Combat");
                        section.VeterancyLevels.Add(vDto);
                    }

                var riverDb = Databases.GetDatabase<RiverDefinition>(false);
                if (riverDb != null)
                    foreach (var r in riverDb.GetValues().Where(x => x != null).OrderBy(x => SafeStaticString(x.Name), StringComparer.Ordinal))
                        section.Rivers.Add(new RiverRuleDto
                        {
                            DefinitionName = SafeStaticString(r.Name), RelatedMovementAbilities = NativeFlags.Describe(r.RelatedMovementAbilities),
                            EntryMovementCostExact = NativeValue.Exact(r.EntryMovementCost), FollowRiverMovementCostExact = NativeValue.Exact(r.FollowRiverMovementCost)
                        });

                if (FiBattleDamageInterval?.GetValue(null) is Array damageIntervals && FiDamageMin != null && FiDamageMax != null)
                    for (int i = 0; i < damageIntervals.Length; i++)
                        if (damageIntervals.GetValue(i) is object item)
                            section.CombatDamageIntervals.Add(new CombatDamageIntervalRuleDto
                            {
                                StrengthDelta = i - 4, MinDamageExact = ReadExact(FiDamageMin, item), MaxDamageExact = ReadExact(FiDamageMax, item)
                            });

                AddStaticStatus(dto, section.CombatStatusDescriptors, DeptDefenseType, "UnitStatusDamagedHuman", "DamagedHuman");
                AddStaticStatus(dto, section.CombatStatusDescriptors, DeptDefenseType, "UnitStatusDamagedVehicle", "DamagedVehicle");
                AddStaticStatus(dto, section.CombatStatusDescriptors, DeptDefenseType, "UnitStatusHeavilyDamagedHuman", "HeavilyDamagedHuman");
                AddStaticStatus(dto, section.CombatStatusDescriptors, DeptDefenseType, "UnitStatusHeavilyDamagedVehicle", "HeavilyDamagedVehicle");
                AddStaticStatus(dto, section.CombatStatusDescriptors, DeptDefenseType, "UnitStatusSuppressed", "Suppressed");
                AddStaticStatus(dto, section.CombatStatusDescriptors, DeptDefenseType, "UnitStatusFortified", "Fortified");
                AddStaticStatus(dto, section.CombatStatusDescriptors, DeptDefenseType, "UnitStatusDugIn", "DugIn");
                AddStaticStatus(dto, section.CombatStatusDescriptors, DeptDefenseType, "UnitStatusIsEmbarked", "Embarked");
                AddStaticStatus(dto, section.CombatStatusDescriptors, DeptDefenseType, "UnitStatusOnRiver", "OnRiver");
                AddStaticStatus(dto, section.CombatStatusDescriptors, DeptDefenseType, "RetreatedUnitStatusName", "Retreated");
                AddStaticStatus(dto, section.CombatStatusDescriptors, DeptDefenseType, "LostAtSeaStatus", "LostAtSea");
                AddStaticStatus(dto, section.CombatStatusDescriptors, DeptDefenseType, "TrespassingStatus", "Trespassing");
                AddStaticStatus(dto, section.CombatStatusDescriptors, DeptDefenseType, "OutlawStatus", "Outlaw");
                AddStaticStatus(dto, section.CombatStatusDescriptors, SimBattleType, "SiegeStatusName", "Siege");
                AddStaticDescriptor(dto, section.CombatStatusDescriptors, DeptDefenseType, "BombardingDescriptorName", "Bombarding", "CombatStatus");
                AddStaticDescriptor(dto, section.CombatStatusDescriptors, DeptDefenseType, "squadronDescriptorName", "SquadronBase", "CombatStatus");
            }
            catch (Exception ex) { dto.Warnings.Add("CombatSiegeAndNukes." + ex.GetType().Name); }
            dto.CombatSiegeAndNukes = section;
        }

        private static BattleConfigTableRuleDto BuildBattleConfigTable(string name, BattleConfigurationDefinition cfg)
        {
            var table = new BattleConfigTableRuleDto { Name = name, MinimumValue = cfg.MinimumValue };
            if (cfg.RangedValues != null)
                for (int i = 0; i < cfg.RangedValues.Length; i++)
                    table.Ranges.Add(new BattleConfigRangeDto { RangeStart = cfg.RangedValues[i].RangeStart, RangeEnd = cfg.RangedValues[i].RangeEnd, Value = cfg.RangedValues[i].Value });
            return table;
        }
    }
}
