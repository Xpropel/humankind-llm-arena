using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using Math = System.Math;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using UIMapper = Amplitude.UI.UIMapper;
using BaseSimulationEntity = Amplitude.Framework.Simulation.BaseSimulationEntity;

namespace HumankindLLMBridge
{
    internal static class PropertyTitleProvider
    {
        private static Func<Dictionary<string, string>> _provider;

        internal static void Register(Func<Dictionary<string, string>> provider)
        {
            Volatile.Write(ref _provider, provider);
        }

        internal static Dictionary<string, string> GetPrimaryTitles()
        {
            var provider = Volatile.Read(ref _provider);
            if (provider == null) return null;
            try { return provider(); }
            catch { CaptureDiagnostics.Unavailable(); return null; }
        }
    }

    internal static partial class OrderExecutor
    {
        private const string NativeBulletpointPrefix = "[Bulletpoint]";

        private static readonly Type ExtSettlementSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Settlement");
        private static readonly Type ExtDistrictSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.District");

        private static readonly Regex PropTitleRichTextRegex = new Regex(
            @"</?(?:c|color|b|i|u|s|size|sprite|indent|align|alpha|line-height|pos|space|voffset|mspace|mark|sub|sup|style|font|material|noparse)(?:=[^>\r\n]*)?\s*/?>|<#[0-9A-Fa-f]{3,8}>",
            RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex PropTitleBracketRegex = new Regex(
            @"\[([A-Za-z][A-Za-z0-9_]*)\]",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex PropTitleWhitespaceRegex = new Regex(
            @"\s+",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly object UiMapperTitleCacheLock = new object();
        private static string UiMapperTitleCacheLanguage;
        private static int UiMapperTitleCacheRevision = -1;
        private static Dictionary<string, string> UiMapperTitleCachePrimary;
        private static Dictionary<string, string> UiMapperTitleCache;

        private static string CleanNativePropertyTitle(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string noRich = PropTitleRichTextRegex.Replace(raw, " ");
            string s = PropTitleWhitespaceRegex.Replace(PropTitleBracketRegex.Replace(noRich, " "), " ").Trim();
            if (s.Length > 0)
                return s.StartsWith("%", StringComparison.Ordinal) ? null : s;
            Match match = PropTitleBracketRegex.Match(noRich);
            if (!match.Success) return null;
            string token = match.Groups[1].Value;
            if (string.Equals(token, "Bulletpoint", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(token, "Bullet", StringComparison.OrdinalIgnoreCase))
                return null;
            if (token.Length > 7 && token.EndsWith("Colored", StringComparison.OrdinalIgnoreCase))
                token = token.Substring(0, token.Length - 7);
            return token.Length > 0 ? token : null;
        }

        private static string ResolveLocalizedUiMapperTitle(string rawTitleKey)
        {
            if (string.IsNullOrWhiteSpace(rawTitleKey)) return null;
            string trimmed = rawTitleKey.Trim();
            string localized = LocalizationResolver.LocalizeKey(trimmed, string.Empty);
            if (!string.IsNullOrWhiteSpace(localized) &&
                !localized.StartsWith("%", StringComparison.Ordinal) &&
                (!trimmed.StartsWith("%", StringComparison.Ordinal) || !string.Equals(localized, trimmed, StringComparison.Ordinal)))
            {
                return CleanNativePropertyTitle(localized);
            }
            if (trimmed.Length > 1 && trimmed[0] == '%')
            {
                string stripped = trimmed.Substring(1);
                localized = LocalizationResolver.LocalizeKey(stripped, string.Empty);
                if (!string.IsNullOrWhiteSpace(localized) &&
                    !localized.StartsWith("%", StringComparison.Ordinal) &&
                    !string.Equals(localized, stripped, StringComparison.Ordinal))
                {
                    return CleanNativePropertyTitle(localized);
                }
            }
            return null;
        }

        private static Dictionary<string, string> GetUiMapperTitleMap()
        {
            string lang = LocalizationResolver.GetCurrentLanguage() ?? string.Empty;
            int rev = Databases.CurrentRevision;
            Dictionary<string, string> primaryMap = PropertyTitleProvider.GetPrimaryTitles();
            lock (UiMapperTitleCacheLock)
            {
                if (UiMapperTitleCache != null &&
                    UiMapperTitleCacheRevision == rev &&
                    string.Equals(UiMapperTitleCacheLanguage, lang, StringComparison.Ordinal) &&
                    ReferenceEquals(UiMapperTitleCachePrimary, primaryMap))
                {
                    return UiMapperTitleCache;
                }
            }

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            bool hasPrimary = false;
            if (primaryMap != null && primaryMap.Count > 0)
            {
                hasPrimary = true;
                foreach (var kv in primaryMap)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value) && !map.ContainsKey(kv.Key))
                        map[kv.Key] = kv.Value;
                }
            }

            bool dbLoaded = false;
            try
            {
                var db = Databases.GetDatabase<UIMapper>(false);
                if (db != null)
                {
                    UIMapper[] values = db.GetValues();
                    if (values != null && values.Length > 0)
                    {
                        dbLoaded = true;
                        for (int i = 0; i < values.Length; i++)
                        {
                            UIMapper mapper = values[i];
                            if (mapper == null || StaticString.IsNullOrEmpty(mapper.Name) || string.IsNullOrWhiteSpace(mapper.Title))
                                continue;
                            string key = mapper.Name.ToString();
                            if (map.ContainsKey(key)) continue;
                            string title = ResolveLocalizedUiMapperTitle(mapper.Title);
                            if (!string.IsNullOrEmpty(title))
                                map[key] = title;
                        }
                    }
                }
            }
            catch { CaptureDiagnostics.Unavailable(); }

            if (dbLoaded || hasPrimary)
            {
                lock (UiMapperTitleCacheLock)
                {
                    UiMapperTitleCacheLanguage = lang;
                    UiMapperTitleCacheRevision = rev;
                    UiMapperTitleCachePrimary = primaryMap;
                    UiMapperTitleCache = map;
                }
            }
            return map;
        }

        private static string TryResolveExactPropertyUiTitle(string propertyName)
        {
            if (string.IsNullOrWhiteSpace(propertyName)) return null;
            var map = GetUiMapperTitleMap();
            return map != null && map.TryGetValue(propertyName, out string title) ? title : null;
        }

        private static void TryReadLivePropertyDetails(
            BaseSimulationEntity entity,
            string propertyName,
            out decimal? currentValueExact,
            out string localizedPropertyName)
        {
            currentValueExact = null;
            localizedPropertyName = null;
            if (entity == null || string.IsNullOrWhiteSpace(propertyName)) return;

            try
            {
                if (entity.TryGetPropertyValue(propertyName, out FixedPoint fp))
                    currentValueExact = NativeValue.Exact(fp);
            }
            catch { CaptureDiagnostics.Unavailable(); }

            try
            {
                localizedPropertyName = TryResolveExactPropertyUiTitle(propertyName);
            }
            catch { CaptureDiagnostics.Unavailable(); }
        }

        private static bool HasNativeBulletpointPrefix(string rawLine)
        {
            if (string.IsNullOrEmpty(rawLine)) return false;
            int i = 0;
            while (i < rawLine.Length && char.IsWhiteSpace(rawLine[i])) i++;
            return i + NativeBulletpointPrefix.Length <= rawLine.Length &&
                   string.Compare(rawLine, i, NativeBulletpointPrefix, 0, NativeBulletpointPrefix.Length, StringComparison.OrdinalIgnoreCase) == 0;
        }

        private static List<PropertyBreakdownLineHierarchyDto> BuildPropertyBreakdownLineHierarchy(PropertyBreakdownOutput output)
        {
            if (output?.Lines == null || output.Lines.Count == 0) return null;
            int count = output.Lines.Count;
            var indents = new int[count];
            for (int i = 0; i < count; i++)
                indents[i] = HasNativeBulletpointPrefix(output.Lines[i].Line) ? 1 : 0;

            var result = new List<PropertyBreakdownLineHierarchyDto>(count);
            for (int i = 0; i < count; i++)
            {
                bool isAggregateCategory =
                    indents[i] == 0 &&
                    output.Lines[i].BaseValue == Amplitude.Mercury.Simulation.BreakdownSources.BaseValues.None &&
                    i + 1 < count &&
                    indents[i + 1] > 0;
                result.Add(new PropertyBreakdownLineHierarchyDto
                {
                    IndentationLevel = (int?)indents[i],
                    IsAggregateCategoryLine = (bool?)isAggregateCategory
                });
            }
            return result;
        }

        private static void TryReadLiveFortificationHeader(
            BaseSimulationEntity settEntity,
            BaseSimulationEntity distEntity,
            out decimal? settlementFortificationExact,
            out int? settlementFortificationLevel,
            out decimal? districtFortificationBonusExact,
            out decimal? districtFortificationHealthRatioExact)
        {
            settlementFortificationExact = null;
            settlementFortificationLevel = null;
            districtFortificationBonusExact = null;
            districtFortificationHealthRatioExact = null;

            try
            {
                if (settEntity != null && ExtSettlementSimType != null && ExtSettlementSimType.IsInstanceOfType(settEntity))
                {
                    if (settEntity.TryGetPropertyValue("Fortification", out FixedPoint fortFp))
                        settlementFortificationExact = NativeValue.Exact(fortFp);
                    if (settEntity.TryGetPropertyValue("FortificationLevel", out FixedPoint lvlFp) &&
                        NativeValue.Present(lvlFp))
                        settlementFortificationLevel = (int?)((int)lvlFp);
                }

                if (distEntity != null && ExtDistrictSimType != null && ExtDistrictSimType.IsInstanceOfType(distEntity))
                {
                    if (distEntity.TryGetPropertyValue("FortificationBonus", out FixedPoint bonusFp))
                        districtFortificationBonusExact = NativeValue.Exact(bonusFp);
                    if (distEntity.TryGetPropertyValue("FortificationHealthRatio", out FixedPoint healthFp))
                        districtFortificationHealthRatioExact = NativeValue.Exact(healthFp);
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                // Leave unreadable readings null rather than fabricating 0.
            }
        }

        private static bool TryReadFortificationHeaderInScope(
            int viewer,
            ulong settlementGuid,
            ulong districtGuid,
            int turn,
            string loadId,
            out decimal? settlementFortificationExact,
            out int? settlementFortificationLevel,
            out decimal? districtFortificationBonusExact,
            out decimal? districtFortificationHealthRatioExact,
            out string failureStatus)
        {
            settlementFortificationExact = null;
            settlementFortificationLevel = null;
            districtFortificationBonusExact = null;
            districtFortificationHealthRatioExact = null;
            failureStatus = null;

            decimal? settFort = null, distBonus = null, distHealth = null;
            int? settLevel = null;
            bool inScope = false, mutexBusy = false;

            for (int attempt = 0; attempt <= TransientDispatchRetryCount; attempt++)
            {
                bool ran = false;
                inScope = false;
                mutexBusy = false;
                if (!MainThreadWork.TryRun(() =>
                {
                    inScope = CityRead.Locked(() =>
                    {
                        if (!LiveCanInspectFortification(viewer,settlementGuid,districtGuid,turn,loadId,
                                out var city,out var district))
                            return false;
                        TryReadLiveFortificationHeader(
                            city, district,
                            out settFort, out settLevel, out distBonus, out distHealth);
                        return true;
                    }, out mutexBusy);
                    ran = true;
                }, MainThreadWork.DefaultTimeoutMs, out _) || !ran)
                {
                    failureStatus = "DispatchUnavailable";
                    return false;
                }
                if (inScope || !mutexBusy || attempt == TransientDispatchRetryCount)
                    break;
                Thread.Sleep(TransientDispatchRetryDelayMs);
            }

            if (!inScope)
            {
                failureStatus = mutexBusy ? "DispatchUnavailable" : "OutOfScope";
                return false;
            }

            settlementFortificationExact = settFort;
            settlementFortificationLevel = settLevel;
            districtFortificationBonusExact = distBonus;
            districtFortificationHealthRatioExact = distHealth;
            return true;
        }
    }
}
