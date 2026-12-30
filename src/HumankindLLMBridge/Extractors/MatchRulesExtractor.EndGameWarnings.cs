using System;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HumankindArena.Contracts;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class MatchRulesExtractor
    {
        internal const string SpaceRaceActivationBugWarning = "EndGame.SpaceRaceIgnoresActivationFlag";
        internal const string TurnLimitTruncatedVsCeilWarning = "EndGame.TurnLimitTruncatedVsCeil";

        internal static float? ReadLiveEndGameTurnLimitMultiplier()
        {
            try
            {
                GameSpeedDefinition def = null;
                object ctrl = FiSbGameSpeedCtrl?.GetValue(null);
                if (ctrl != null && FiCurrentGameSpeedDef != null)
                    def = FiCurrentGameSpeedDef.GetValue(ctrl) as GameSpeedDefinition;
                if (def == null)
                {
                    var gameData = UISnapshots.GameSnapshot?.PresentationData;
                    if (gameData != null && !StaticString.IsNullOrEmpty(gameData.GameSpeedDefinitionName))
                        Databases.GetDatabase<GameSpeedDefinition>(false)?.TryGetValue(gameData.GameSpeedDefinitionName, out def);
                }
                return def != null ? NativeValue.Reading(def.EndGameTurnLimitMultiplier) : null;
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        // [ERRATA-2 / B3] and [ERRATA-5 / B8]: emits compact rule warnings preserved by CloneWithDynamicFields.
        internal static void AppendEndGameBugWarnings(MatchRulesSnapshotDto dto, EndGameRulesDto section)
        {
            if (dto?.Warnings == null || section?.Conditions == null)
                return;

            if (section.Conditions.Exists(c =>
                    c != null &&
                    c.TypeName == nameof(EndGameConditionType.SpaceRace) &&
                    c.IsEnabled == false) &&
                !dto.Warnings.Contains(SpaceRaceActivationBugWarning))
            {
                dto.Warnings.Add(SpaceRaceActivationBugWarning);
            }

            float? mult = dto.GameSpeed?.EndGameTurnLimitMultiplier;
            if (!mult.HasValue)
                return;
            for (int i = 0; i < section.Conditions.Count; i++)
            {
                var c = section.Conditions[i];
                if (c == null || c.TypeName != nameof(EndGameConditionType.TurnLimit) || c.IsEnabled != true)
                    continue;
                int? ceil = CompleteHumanStateExtractor.ComputeEffectiveTurnLimitCeil(c.TurnLimit, mult);
                int? trunc = CompleteHumanStateExtractor.ComputeEffectiveTurnLimitTrunc(c.TurnLimit, mult);
                if (ceil.HasValue && trunc.HasValue && ceil.Value != trunc.Value &&
                    !dto.Warnings.Contains(TurnLimitTruncatedVsCeilWarning))
                {
                    dto.Warnings.Add(TurnLimitTruncatedVsCeilWarning);
                }
            }
        }
    }
}
