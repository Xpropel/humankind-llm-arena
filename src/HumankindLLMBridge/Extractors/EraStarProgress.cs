using System;
using System.Collections.Generic;
using System.Globalization;
using HumankindArena.PlayerScope;
using Math = System.Math;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.UI;
using HumankindArena.Contracts;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // GameSnapshot.EraStarInfo includes unused pool entries. Never convert those slots to
        // synthetic objectives. Read only earned levels, never future/padded reward and turn slots.
        private static void ExtractEraStarProgress(EraAndCultureState era, AIEmpire me, EmpireInfo? uiInfo, int turn, List<string> warnings = null)
        {
            if (me.EraStarInfo==null || me.EraStarInfoLength<0 || me.EraStarInfoLength>me.EraStarInfo.Length) return;
            int count=me.EraStarInfoLength;
            IDatabase<EraStarDefinition> eraStarDb = null;
            IDatabase<UIMapper> uiMapperDb = null;
            try
            {
                eraStarDb = Databases.GetDatabase<EraStarDefinition>(false);
                uiMapperDb = Databases.GetDatabase<UIMapper>(false);
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                // Fail-closed when databases are not yet ready.
            }
            var rows=CultureReadings.StarDetails(me.EmpireIndex,me.EraDefinitionIndex);
            int length = rows != null ? rows.Length : 0;
            if (rows==null && uiInfo.HasValue && uiInfo.Value.EmpireIndex==me.EmpireIndex &&
                uiInfo.Value.EraIndex==me.EraDefinitionIndex && uiInfo.Value.CurrentFactionDefinitionName==me.FactionName)
            {
                var copy=uiInfo.Value.EraStarInfo;
                rows=copy.Data;
                if (rows!=null && copy.Length>=0 && copy.Length<=rows.Length)length=copy.Length;
            }
            // A released slot can still contain a name, thresholds and rewards.
            // Attach only a complete set in the same order as the owner's
            // compressed AI projection. Do not mix details from two generations.
            if (length>0)
            {
                var matched=new List<EraStarDto>();
                var names=new HashSet<string>(StringComparer.Ordinal);
                bool same=true;
                for (int i=0;i<length;i++)
                {
                    var s=rows[i];
                    if (s.PoolAllocationIndex<0)continue;
                    if (matched.Count>=count || s.Thresholds==null || s.Thresholds.Length==0 || s.Level<0 ||
                        StaticString.IsNullOrEmpty(s.EraStarDefinitionName) || !names.Add(s.EraStarDefinitionName.ToString()))
                    { same=false; break; }
                    var ai=me.EraStarInfo[matched.Count];
                    var target=s.Thresholds[Math.Min(s.Level,s.Thresholds.Length-1)];
                    if (!ViewerEraStars.SameRow(i,s.PoolAllocationIndex,
                        (s.EraStarDefinitionName.ToString(),s.GameplayOrientation.ToString(),s.Thresholds.Length,s.Level,s.Score.Raw,target.Raw),
                        (ai.EraStarDefinitionName.ToString(),ai.GameplayOrientation.ToString(),ai.NumberOfLevels,ai.CurrentLevel,ai.CurrentScore.Raw,ai.Target.Raw)))
                    { same=false; break; }
                    bool maxed = s.Level >= s.Thresholds.Length;
                    var star = new EraStarDto
                    {
                        DefinitionName = s.EraStarDefinitionName.ToString(),
                        LocalizedName = LocalizationResolver.Localize(s.EraStarDefinitionName),
                        Orientation = s.GameplayOrientation.ToString(),
                        UnlockedLevel = s.Level,
                        MaxLevel = s.Thresholds.Length,
                        CurrentScore = NativeValue.Number(s.Score),
                        CurrentScoreExact = NativeValue.Exact(s.Score),
                        NextThreshold = maxed ? null : NativeValue.Price(s.Thresholds[s.Level]),
                        NextThresholdExact = maxed ? null : NativeValue.ExactPrice(s.Thresholds[s.Level]),
                        // ExtraThreshold is a private next-occurrence evaluation.
                        // The player has the current thresholds and public rules.
                        FameReward = maxed ? null : NativeValue.Price(s.CurrentRewardWithFameBonus),
                        FameRewardExact = maxed ? null : NativeValue.ExactPrice(s.CurrentRewardWithFameBonus),
                        FameRewardKnown = !maxed && NativeValue.Cost(s.CurrentRewardWithFameBonus),
                        CurrentRewardBeforeFameBonus = maxed ? null : NativeValue.Price(s.CurrentReward),
                        CurrentRewardBeforeFameBonusExact = maxed ? null : NativeValue.ExactPrice(s.CurrentReward)
                    };
                    PopulateNativeEraStarMetadata(
                        star,
                        s.EraStarDefinitionName,
                        s.GameplayOrientation,
                        me.FactionOrientation,
                        NativeValue.ExactPrice(target),
                        star.CurrentScoreExact,
                        eraStarDb,
                        uiMapperDb);
                    for (int k = 0; k < s.Thresholds.Length; k++)
                    {
                        star.AllThresholds.Add(NativeValue.Price(s.Thresholds[k]));
                        star.AllThresholdsExact.Add(NativeValue.ExactPrice(s.Thresholds[k]));
                        if (k >= s.Level) continue;
                        var earned = new EarnedEraStarTierDto { Level = k + 1 };
                        earned.UnlockTurn=ViewerEraStars.EarnedTurn(s.UnlockTurn,k,s.Level,turn);
                        if (s.UnlockedRewards != null && k < s.UnlockedRewards.Length)
                        {
                            earned.UnlockedReward = NativeValue.Price(s.UnlockedRewards[k]);
                            earned.UnlockedRewardExact = NativeValue.ExactPrice(s.UnlockedRewards[k]);
                        }
                        if (earned.UnlockTurn.HasValue || earned.UnlockedReward.HasValue) star.EarnedTiers.Add(earned);
                    }
                    matched.Add(star);
                }
                if (same && matched.Count==count)
                {
                    era.EraStars.AddRange(matched);
                    return;
                }
                if (warnings != null) warnings.Add("EraStars.FallbackToAiSnapshot");
            }

            // An incomplete UI row should not lose the AI snapshot's actual tier count or target.
            // AI.EraStarInfo has no Fame field. Keep that unknown, distinct from a zero reward.
            var unique=new Dictionary<string,int>(StringComparer.Ordinal);
            for (int i=0;i<count;i++)
            {
                var key=me.EraStarInfo[i].EraStarDefinitionName;
                if (StaticString.IsNullOrEmpty(key)) continue;
                string id=key.ToString();
                unique[id]=unique.TryGetValue(id,out int n)?n+1:1;
            }
            for (int i = 0; i < count; i++)
            {
                var s = me.EraStarInfo[i];
                if (StaticString.IsNullOrEmpty(s.EraStarDefinitionName) || s.NumberOfLevels <= 0 || s.NumberOfLevels == int.MaxValue || s.CurrentLevel < 0) continue;
                string name = s.EraStarDefinitionName.ToString();
                if (s.CurrentLevel>s.NumberOfLevels || unique[name]!=1)continue;
                bool maxed = s.CurrentLevel >= s.NumberOfLevels;
                var star = new EraStarDto
                {
                    DefinitionName = name,
                    LocalizedName = LocalizationResolver.Localize(s.EraStarDefinitionName),
                    Orientation = s.GameplayOrientation.ToString(),
                    UnlockedLevel = s.CurrentLevel,
                    MaxLevel = s.NumberOfLevels,
                    CurrentScore = NativeValue.Number(s.CurrentScore),
                    CurrentScoreExact = NativeValue.Exact(s.CurrentScore),
                    NextThreshold = maxed ? null : NativeValue.Price(s.Target),
                    NextThresholdExact = maxed ? null : NativeValue.ExactPrice(s.Target),
                    FameRewardKnown = false
                };
                PopulateNativeEraStarMetadata(
                    star,
                    s.EraStarDefinitionName,
                    s.GameplayOrientation,
                    me.FactionOrientation,
                    NativeValue.ExactPrice(s.Target),
                    star.CurrentScoreExact,
                    eraStarDb,
                    uiMapperDb);
                era.EraStars.Add(star);
            }
        }

        private static void PopulateNativeEraStarMetadata(
            EraStarDto star,
            StaticString defName,
            GameplayOrientation starOrientation,
            GameplayOrientation empireOrientation,
            decimal? displayThreshold,
            decimal? currentScore,
            IDatabase<EraStarDefinition> eraStarDb,
            IDatabase<UIMapper> uiMapperDb)
        {
            if (star == null) return;
            try
            {
                EraStarDefinition eraStarDef = null;
                if (eraStarDb != null && !StaticString.IsNullOrEmpty(defName))
                    eraStarDb.TryGetValue(defName, out eraStarDef);

                bool hasOrientation = starOrientation != GameplayOrientation.None &&
                                      starOrientation != GameplayOrientation.Count;
                star.IsAffinityStar = eraStarDef != null
                    ? (bool?)(eraStarDef.EnableGameplayOrientationBonus && hasOrientation && starOrientation == empireOrientation)
                    : null;

                if (uiMapperDb != null && !StaticString.IsNullOrEmpty(defName) &&
                    uiMapperDb.TryGetValue(defName, out UIMapper mapper) && mapper != null &&
                    !string.IsNullOrEmpty(mapper.Description))
                {
                    string thresholdText = displayThreshold.HasValue
                        ? displayThreshold.Value.ToString("0.###", CultureInfo.InvariantCulture)
                        : string.Empty;
                    string scoreText = currentScore.HasValue
                        ? currentScore.Value.ToString("0.###", CultureInfo.InvariantCulture)
                        : string.Empty;
                    // Mirror native GameUtils.EraStarsUtils.LocalizeDescription: pass (threshold, score)
                    // directly to ILocalizationService so native parameter formatting ({0}, {1}, plural rules)
                    // renders the true score instead of collapsing to the threshold.
                    string nativeText = (thresholdText.Length > 0 && scoreText.Length > 0)
                        ? LocalizationResolver.LocalizeKeyWithParams(
                            mapper.Description,
                            thresholdText,
                            (float)displayThreshold.Value,
                            scoreText,
                            (float)currentScore.Value)
                        : string.Empty;
                    if (string.IsNullOrEmpty(nativeText) && mapper.Description.Length > 1 && mapper.Description[0] == '%' &&
                        thresholdText.Length > 0 && scoreText.Length > 0)
                    {
                        nativeText = LocalizationResolver.LocalizeKeyWithParams(
                            mapper.Description.Substring(1),
                            thresholdText,
                            (float)displayThreshold.Value,
                            scoreText,
                            (float)currentScore.Value);
                    }
                    string rawDesc = !string.IsNullOrEmpty(nativeText)
                        ? nativeText
                        : ResolveLocalizationDisplayText(mapper.Description);
                    string formatted = FormatEraStarDescriptionText(rawDesc, thresholdText, scoreText);
                    if (!string.IsNullOrEmpty(formatted))
                        star.LocalizedDescription = formatted;
                }

                if (hasOrientation)
                {
                    string orientKey = "GameplayOrientation" + starOrientation.ToString();
                    string resolvedOrient = null;
                    if (uiMapperDb != null && uiMapperDb.TryGetValue(new StaticString(orientKey), out UIMapper orientMapper) &&
                        orientMapper != null && !string.IsNullOrEmpty(orientMapper.Title))
                    {
                        resolvedOrient = MatchRulesExtractor.CleanRichText(ResolveLocalizationDisplayText(orientMapper.Title));
                    }
                    if (string.IsNullOrEmpty(resolvedOrient))
                    {
                        resolvedOrient = MatchRulesExtractor.CleanRichText(ResolveLocalizationDisplayText("%" + orientKey + "Title"));
                    }
                    if (!string.IsNullOrEmpty(resolvedOrient))
                        star.LocalizedOrientation = resolvedOrient;
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                // Fail-closed: preserve core EraStarDto progress even if optional metadata lookup throws.
            }
        }

        internal static string FormatEraStarDescriptionText(string rawDesc, string thresholdText, string scoreText)
        {
            if (string.IsNullOrEmpty(rawDesc)) return null;
            string formatted = rawDesc;
            if (formatted.IndexOf("{0}", StringComparison.Ordinal) >= 0 && !string.IsNullOrEmpty(thresholdText))
                formatted = formatted.Replace("{0}", thresholdText);
            if (formatted.IndexOf("{1}", StringComparison.Ordinal) >= 0 && !string.IsNullOrEmpty(scoreText))
                formatted = formatted.Replace("{1}", scoreText);
            if (formatted.IndexOf("{2}", StringComparison.Ordinal) >= 0)
                formatted = formatted.Replace("{2}", string.Empty);
            if (formatted.IndexOf("{0}", StringComparison.Ordinal) >= 0 ||
                formatted.IndexOf("{1}", StringComparison.Ordinal) >= 0 ||
                formatted.IndexOf("{2}", StringComparison.Ordinal) >= 0)
            {
                return null;
            }
            return MatchRulesExtractor.CleanRichText(formatted);
        }
    }
}
