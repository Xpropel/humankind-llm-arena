using System;
using System.Collections.Generic;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Batch 2 (P0-B) end-game extraction, upgraded to synchronous L1 primary. Data sources:
    /// <list type="bullet">
    /// <item>read-only synchronous L1 <c>Sandbox.EndGameController</c> + <c>Sandbox.FameRankingController</c>
    /// + <c>Sandbox.MajorEmpires[i].FameScore.Value</c> + L4 <c>Data.Simulation.EndGameDefinition</c>
    /// (status / definition name / turn limit / post-end / block-continue / activation switches /
    /// public rule parameters / terminal EndGame rankings &amp; final fame);</item>
    /// <item>guarded fallback to allowed global snapshot <c>Interop.EndGameSnapshot.PresentationData</c>
    /// only when synchronous L1 is unavailable or a controller field is missing;</item>
    /// </list>
    /// Hard rules: <c>EndGameConditionStates</c>/activation is an enable switch, never progress or
    /// "met"; the engine trigger/validity methods are never invoked; rankings / final fame are only
    /// emitted once the engine status is exactly "EndGame" (no early outcome leak).
    /// </summary>
    internal static partial class CompleteHumanStateExtractor
    {
        private static void ExtractEndGameStateForViewer(
            EmpireCompleteHumanView view,
            AIEmpire me,
            Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap)
        {
            if (view == null || me == null) return;
            var end = view.Meta.EndGame;
            var controller = SandboxLegalityAccess.TryGetEndGameControllerFacts();
            var ui = UISnapshots.EndGameSnapshot?.PresentationData;

            // ---- status / definition / rule switches (synchronous L1 primary, allowed snapshot fallback) ----
            if (controller.Available && controller.Status.HasValue)
                end.EndGameStatus = controller.Status.Value.ToString();
            else if (ui != null)
            {
                string uiStatus = ui.EndGameStatus.ToString();
                if (!string.IsNullOrEmpty(uiStatus))
                    end.EndGameStatus = uiStatus;
            }

            if (controller.Available && !string.IsNullOrEmpty(controller.DefinitionName))
                end.DefinitionName = controller.DefinitionName;
            else if (ui != null)
            {
                var definitionName = ui.EndGameConditionDefinitionName;
                if (!StaticString.IsNullOrEmpty(definitionName)) end.DefinitionName = definitionName.ToString();
            }
            end.ActiveDefinitionName = controller.DefinitionName;
            end.IsEndless = controller.IsEndless;

            if (controller.Available)
                end.TurnLimit = controller.TurnLimit;
            else if (ui != null && ui.TurnLimit > 0 && ui.TurnLimit < int.MaxValue)
                end.TurnLimit = ui.TurnLimit;

            end.IsInPostEndGame = controller.Available && controller.IsInPostEndGame.HasValue
                ? controller.IsInPostEndGame
                : (ui != null ? (bool?)ui.IsInPostEndGame : controller.IsInPostEndGame);
            end.BlockContinueGame = controller.Available && controller.BlockContinueGame.HasValue
                ? controller.BlockContinueGame
                : (ui != null ? (bool?)ui.BlockContinueGame : controller.BlockContinueGame);

            // Only finalized public phases may expose a current trigger. A pending
            // controller signal, unknown status or missing field is not a negative verdict.
            EndGameConditionType? triggeredType = null;
            if (end.EndGameStatus == "LastTurn" || end.EndGameStatus == "EndGame")
            {
                if (controller.Available && controller.Status?.ToString() == end.EndGameStatus)
                    triggeredType = controller.TriggeredType;
                if ((!triggeredType.HasValue || triggeredType == EndGameConditionType.None) &&
                    ui != null && ui.EndGameStatus.ToString() == end.EndGameStatus &&
                    (!controller.Available || string.IsNullOrEmpty(controller.DefinitionName) ||
                     (!StaticString.IsNullOrEmpty(ui.EndGameConditionDefinitionName) &&
                      string.Equals(ui.EndGameConditionDefinitionName.ToString(), controller.DefinitionName, StringComparison.Ordinal))))
                    triggeredType = ui.EndGameConditionType;
            }
            BuildEndGameConditions(view, end, ui, controller, triggeredType);
            int? ceiling=gameSnap?.EndGameConditionEraLimit;
            if (ceiling>=0 && end.Conditions.Exists(c => c.IsEnabled == true && !c.IsHidden &&
                c.TypeName == nameof(EndGameConditionType.EraLimit) && c.EraLimit == ceiling))
                view.Meta.EndGameEraLimit = ceiling;
            if (triggeredType.HasValue && triggeredType != EndGameConditionType.None &&
                (end.Conditions.Exists(c => c.IsTriggered == true) || BridgeViewerSafetyRules.CanExposeFinalRankings(end.EndGameStatus)))
                end.TriggeredConditionType = triggeredType.ToString();

            // A controller may retain a value from a hidden, disabled or previous rule.
            // The condition holds the definition's base count. This scalar is the public game clock.
            if (end.TurnLimit <= 0 || end.IsEndless == true || ShouldSuppressDisabledTurnLimit(end.Conditions))
                end.TurnLimit = null;

            // ---- final rankings / final fame: only when the engine has actually reached EndGame ----
            if (BridgeViewerSafetyRules.CanExposeFinalRankings(end.EndGameStatus) &&
                ReadFinalScoreboard(view.Meta.NumberOfMajorEmpires,ui,controller) is FinalScoreboardDto final)
            {
                for(int rank=0;rank<final.RankedEmpireIndexes.Length;rank++)
                {
                    int index=final.RankedEmpireIndexes[rank];
                    var major=FindMajorEmpire(gameSnap,index);
                    var fame=final.FinalFamePerEmpireIndex[index];
                    end.FinalRankedEmpireIndexes.Add(index);
                    end.RankedEmpires.Add(new EndGameRankedEmpireDto
                    {
                        EmpireIndex=index, EmpireName=major?.EmpireName, Rank=rank+1,
                        FinalFameExact=fame, FinalFame=(float?)fame, IsAlive=major?.IsAlive,
                        IsSelf=index==me.EmpireIndex
                    });
                }
                end.FinalRankingsAvailable=true;
            }

            // Keep the legacy scalar in sync with the engine truth we just resolved.
            if (!string.IsNullOrEmpty(end.EndGameStatus))
                view.Meta.GlobalEndGameStatus = end.EndGameStatus;
        }

        private static void BuildEndGameConditions(
            EmpireCompleteHumanView view,
            EndGameStatusDto end,
            EndGameSnapshot.Data ui,
            SandboxLegalityAccess.EndGameControllerFacts controller,
            EndGameConditionType? triggeredType)
        {
            if (controller.Conditions.Count > 0)
            {
                string uiDefName = ui != null && !StaticString.IsNullOrEmpty(ui.EndGameConditionDefinitionName)
                    ? ui.EndGameConditionDefinitionName.ToString() : string.Empty;
                for (int i = 0; i < controller.Conditions.Count; i++)
                {
                    var rule = controller.Conditions[i];
                    // A missing definition means its Hidden flag is also unknown.
                    if (rule.DefinitionData == null || rule.Hidden) continue;
                    var dto = new EndGameConditionDto
                    {
                        DefinitionName = rule.DefinitionData != null ? rule.DefinitionData.GetType().Name : string.Empty,
                        TypeName = rule.TypeKnown ? rule.Type.ToString() : InferConditionTypeName(rule.DefinitionData),
                        IsEnabled = rule.Enabled ?? (ui?.EndGameConditionStates != null && !string.IsNullOrEmpty(uiDefName) &&
                            string.Equals(uiDefName, controller.DefinitionName, StringComparison.Ordinal) &&
                            ui.EndGameConditionStates.Length == controller.Conditions.Count
                                ? (bool?)ui.EndGameConditionStates[i] : null),
                        IsTriggered = rule.TypeKnown && triggeredType.HasValue
                            ? (bool?)(triggeredType != EndGameConditionType.None && rule.Type == triggeredType) : null,
                        IsHidden = rule.Hidden,
                        // The arena must never compute condition satisfaction: no sim trigger APIs.
                        IsMetKnown = false,
                        IsMet = null
                    };
                    FillEndGameConditionParameters(dto, rule.DefinitionData);
                    end.Conditions.Add(dto);
                }
                return;
            }

            // Positional switches alone cannot distinguish hidden rules from visible ones.
            if (ui?.EndGameConditionStates != null)
            {
                view.DiagnosticsWarnings.Add(
                    "EndGame: condition visibility unavailable. Individual rule details withheld.");
            }
        }

        private static bool ShouldSuppressDisabledTurnLimit(List<EndGameConditionDto> conditions)
        {
            if (conditions == null) return true;
            foreach (var c in conditions)
            {
                if (c == null || c.IsHidden || c.IsEnabled != true || string.IsNullOrEmpty(c.TypeName)) continue;
                if (Enum.TryParse(c.TypeName, false, out EndGameConditionType conditionType) &&
                    conditionType == EndGameConditionType.TurnLimit && c.TypeName == conditionType.ToString())
                    return false;
            }
            return true;
        }

        private static void FillEndGameConditionParameters(
            EndGameConditionDto dto,
            Amplitude.Mercury.Data.Simulation.EndGameCondition definition)
        {
            if (definition == null) return;
            switch (definition)
            {
                case EndGameCondition_TurnLimit turnLimit:
                    dto.TurnLimit = PublicTimer(turnLimit.TurnLimit);
                    AddNote(dto, "FirstNotificationDelay", turnLimit.FirstNotificationDelay);
                    AddNote(dto, "SecondNotificationDelay", turnLimit.SecondNotificationDelay);
                    // [ERRATA-3 / B7]: EndGameCondition_TurnLimit.TryNotify reads FirstNotificationDelay for both V_1 and V_2;
                    // the second (LastNotification) branch is dead code even when First == Second.
                    AddNote(dto, "SecondNotificationDelayBug", "DeadCode_EngineUsesFirstNotificationDelayTwice_B7");
                    float? turnLimitMultiplier = MatchRulesExtractor.ReadLiveEndGameTurnLimitMultiplier();
                    int? effectiveCeil = ComputeEffectiveTurnLimitCeil(dto.TurnLimit, turnLimitMultiplier);
                    int? effectiveTrunc = ComputeEffectiveTurnLimitTrunc(dto.TurnLimit, turnLimitMultiplier);
                    if (effectiveCeil.HasValue)
                        AddNote(dto, "EffectiveTurnLimitCeil", effectiveCeil.Value);
                    if (effectiveTrunc.HasValue && effectiveCeil.HasValue && effectiveTrunc.Value != effectiveCeil.Value)
                        AddNote(dto, "EngineBug_B8", "TurnLimitTruncatedVsCeil:" + effectiveTrunc.Value + "!=" + effectiveCeil.Value);
                    return;
                case EndGameCondition_SpaceRace _:
                    // [ERRATA-2 / B3]: Both EndGameController.TriggerEndGameAtEndOfTurn(13) and
                    // EndGameCondition_SpaceRace.SimulationEventRaised_EmpireWideConstructionStarted ignore
                    // EndGameConditionActivation[i]; IsValid() always returns false.
                    AddNote(dto, "EngineBug_B3", "SpaceRaceIgnoresActivationFlag");
                    AddNote(dto, "EngineBug_B3_Detail", "TriggerEndGameAtEndOfTurn_And_SimulationEventRaised_EmpireWideConstructionStarted_IgnoreActivation_IsValidAlwaysFalse");
                    return;
                case EndGameCondition_Scenario_SolomonIsland _:
                    // Verified NOT a bug: TryNotify duplicates sum0 on stack for the threshold comparison.
                    return;
                case EndGameCondition_ValueTreshold valueThreshold:
                    dto.ValueThreshold = NativeValue.Price(valueThreshold.Value);
                    dto.ValueThresholdExact = NativeValue.ExactPrice(valueThreshold.Value);
                    dto.ThresholdType = valueThreshold.TresholdType.ToString();
                    AppendOptionalEmpireIndexes(dto, valueThreshold.OptionalEmpireIndexes, checkSequentialCtorB4: true);
                    return;
                case EndGameCondition_EraLimit eraLimit:
                    var eraName = eraLimit.EndingEraReference.ElementName;
                    var eras = Databases.GetDatabase<EraDefinition>(false);
                    if (eras != null && !StaticString.IsNullOrEmpty(eraName) &&
                        eras.TryGetValue(eraName, out EraDefinition era) && era != null && era.EraIndex >= 0)
                        dto.EraLimit = era.EraIndex;
                    dto.EraStarLevelThresholdByCategory = PublicTimer(eraLimit.EraStarLevelThresholdByCategory);
                    dto.OptionalTurnBeforeTrigger = PublicTimer(eraLimit.OptionalTurnBeforeTrigger);
                    AddNote(dto, "Trigger", eraLimit.Trigger.ToString());
                    AppendOptionalEmpireIndexes(dto, eraLimit.OptionalEmpireIndexes);
                    return;
                case EndGameCondition_AllPlayerVassalized vassalized:
                    dto.NumberOfConcurentTurnBeforeEnd = PublicTimer(vassalized.NumberOfConcurentTurnBeforeEnd);
                    return;
                case EndGameCondition_Pollution pollution:
                    if (LateWarL1Pools.TryReadEndGamePollutionThreshold(out var l1PollThreshold))
                    {
                        dto.ValueThreshold = NativeValue.Price(l1PollThreshold);
                        dto.ValueThresholdExact = NativeValue.ExactPrice(l1PollThreshold);
                    }
                    else if (AISnapshots.Pollution != null)
                    {
                        dto.ValueThreshold = NativeValue.Price(AISnapshots.Pollution.EndGamePollutionThreshold);
                        dto.ValueThresholdExact = NativeValue.ExactPrice(AISnapshots.Pollution.EndGamePollutionThreshold);
                    }
                    AddNote(dto, "FirstNotificationPollutionDelta", NativeValue.Exact(pollution.FirstNotificationPollutionDelta));
                    return;
                case EndGameCondition_DeedAccomplished deed:
                    AddNote(dto, "TriggerValue", deed.TriggerValue);
                    AppendOptionalEmpireIndexes(dto, deed.OptionalEmpireIndexes, checkSequentialCtorB4: true);
                    return;
                case EndGameCondition_SpecificDiplomaticRelation relation:
                    AddNote(dto, "RequiredDiplomaticState", relation.RequiredDiplomaticState.ToString());
                    AppendOptionalEmpireIndexes(dto, relation.OptionalEmpireIndexes, checkSequentialCtorB4: true);
                    return;
                case EndGameCondition_WarWon warWon:
                    AppendOptionalEmpireIndexes(dto, warWon.OptionalVictorEmpireIndexes);
                    AppendOptionalEmpireIndexes(dto, warWon.OptionalLoserEmpireIndexes);
                    return;
                case EndGameCondition_BattleWon battleWon:
                    AddNote(dto, "VictoryType", battleWon.VictoryType.ToString());
                    AddNote(dto, "BattleType", battleWon.BattleType.ToString());
                    AppendOptionalEmpireIndexes(dto, battleWon.OptionalVictorEmpireIndexes);
                    AppendOptionalEmpireIndexes(dto, battleWon.OptionalLoserEmpireIndexes);
                    return;
                case EndGameCondition_EmpireEliminated eliminated:
                    AppendOptionalEmpireIndexes(dto, eliminated.OptionalEmpireIndexes, checkSequentialCtorB4: true);
                    return;
                case EndGameCondition_EndGameResearchesDone researches:
                    AddNote(dto, "TechnologyCount", researches.Technologies?.Length);
                    if (researches.Technologies != null)
                    {
                        for (int ti = 0; ti < researches.Technologies.Length; ti++)
                        {
                            var techRef = researches.Technologies[ti];
                            if (!StaticString.IsNullOrEmpty(techRef.ElementName))
                                dto.RequiredTechnologies.Add(techRef.ElementName.ToString());
                        }
                    }
                    return;
            }

            // Unknown subclasses have no reviewed player-visible parameters.
        }

        // B4: DeedAccomplished, EmpireEliminated, SpecificDiplomaticRelation, and ValueTreshold ctors
        // read OptionalEmpireIndexes.Length and assign Sandbox.MajorEmpires[i], never OptionalEmpireIndexes[i].
        internal static bool IsContiguousFromZero(int[] indexes)
        {
            if (indexes == null || indexes.Length == 0) return true;
            for (int i = 0; i < indexes.Length; i++)
            {
                if (indexes[i] != i) return false;
            }
            return true;
        }

        // [ERRATA-5 / B8]: Matches Unity Mathf.CeilToInt((float)TurnLimit * (float)EndGameTurnLimitMultiplier).
        // net472 lacks MathF, so multiply in float first before widening to double for Math.Ceiling.
        internal static int? ComputeEffectiveTurnLimitCeil(int? baseTurnLimit, float? endGameTurnLimitMultiplier)
        {
            if (!baseTurnLimit.HasValue || baseTurnLimit.Value <= 0 || baseTurnLimit.Value == int.MaxValue ||
                !endGameTurnLimitMultiplier.HasValue)
                return null;
            float mult = endGameTurnLimitMultiplier.Value;
            if (float.IsNaN(mult) || float.IsInfinity(mult) || mult <= 0f)
                return null;
            float product = (float)baseTurnLimit.Value * mult;
            if (float.IsNaN(product) || float.IsInfinity(product) || product <= 0f || product >= int.MaxValue)
                return null;
            double ceil = System.Math.Ceiling((double)product);
            if (double.IsNaN(ceil) || double.IsInfinity(ceil) || ceil <= 0d || ceil > int.MaxValue)
                return null;
            return (int)ceil;
        }

        // [ERRATA-5 / B8]: Matches EndGameController.SetEndGameCondition conv.i4 truncation.
        internal static int? ComputeEffectiveTurnLimitTrunc(int? baseTurnLimit, float? endGameTurnLimitMultiplier)
        {
            if (!baseTurnLimit.HasValue || baseTurnLimit.Value <= 0 || baseTurnLimit.Value == int.MaxValue ||
                !endGameTurnLimitMultiplier.HasValue)
                return null;
            float mult = endGameTurnLimitMultiplier.Value;
            if (float.IsNaN(mult) || float.IsInfinity(mult) || mult <= 0f)
                return null;
            float product = (float)baseTurnLimit.Value * mult;
            if (float.IsNaN(product) || float.IsInfinity(product) || product <= 0f || product >= int.MaxValue)
                return null;
            return (int)product;
        }

        private static void AppendOptionalEmpireIndexes(EndGameConditionDto dto, int[] indexes, bool checkSequentialCtorB4 = false)
        {
            if (indexes == null || indexes.Length == 0) return;
            AddNote(dto, "OptionalEmpireIndexes", string.Join(",", indexes));
            if (checkSequentialCtorB4)
            {
                bool contiguous = IsContiguousFromZero(indexes);
                AddNote(dto, "IsContiguousFromZero", contiguous ? "true" : "false");
                if (!contiguous)
                    AddNote(dto, "EngineBug_B4", "CtorIndexesMajorEmpiresSequentially");
            }
        }

        private static void AddNote(EndGameConditionDto dto, string key, object value)
        {
            if (dto == null || string.IsNullOrEmpty(key) || value == null) return;
            string text = value as string;
            if (text == null)
            {
                try { text = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture); }
                catch { text = value.ToString(); }
            }
            if (string.IsNullOrEmpty(text)) return;
            dto.ParameterNotes.Add(key + "=" + text);
        }

        /// <summary>
        /// Maps the L4 condition definition class to the engine <c>EndGameConditionType</c> name without
        /// fabricating runtime state. Used only when the simulation condition's type property is
        /// unavailable; the 1:1 class/type relationship is engine-defined data.
        /// Note [ERRATA-1]: Custom (16) is an enum value only and has no Data/Simulation subclass.
        /// </summary>
        private static string InferConditionTypeName(Amplitude.Mercury.Data.Simulation.EndGameCondition definition)
        {
            if (definition == null) return string.Empty;
            if (definition is EndGameCondition_TurnLimit) return EndGameConditionType.TurnLimit.ToString();
            if (definition is EndGameCondition_ValueTreshold) return EndGameConditionType.ValueThreshold.ToString();
            if (definition is EndGameCondition_EraLimit) return EndGameConditionType.EraLimit.ToString();
            if (definition is EndGameCondition_AllPlayerVassalized) return EndGameConditionType.AllEmpireVassalized.ToString();
            if (definition is EndGameCondition_Pollution) return EndGameConditionType.Pollution.ToString();
            if (definition is EndGameCondition_EmpireEliminated) return EndGameConditionType.EmpireEliminated.ToString();
            if (definition is EndGameCondition_WarWon) return EndGameConditionType.WarWon.ToString();
            if (definition is EndGameCondition_BattleWon) return EndGameConditionType.BattleWon.ToString();
            if (definition is EndGameCondition_DeedAccomplished) return EndGameConditionType.DeedAccomplished.ToString();
            if (definition is EndGameCondition_SpecificDiplomaticRelation) return EndGameConditionType.SpecificDiplomaticRelation.ToString();
            if (definition is EndGameCondition_PathCuriosity) return EndGameConditionType.PathCuriosity.ToString();
            if (definition is EndGameCondition_EndGameResearchesDone) return EndGameConditionType.AllResearchesDone.ToString();
            if (definition is EndGameCondition_SpaceRace) return EndGameConditionType.SpaceRace.ToString();
            if (definition is EndGameCondition_Scenario_SolomonIsland) return EndGameConditionType.Scenario_SolomonIsland.ToString();
            return string.Empty;
        }

        private static AIEmpire FindMajorEmpire(Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap, int empireIndex)
        {
            if (gameSnap?.MajorEmpires == null || empireIndex < 0) return null;
            for (int i = 0; i < gameSnap.MajorEmpires.Length; i++)
            {
                var major = gameSnap.MajorEmpires[i];
                if (major != null && major.EmpireIndex == empireIndex) return major;
            }
            return null;
        }
    }
}
