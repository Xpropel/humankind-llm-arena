using System;
using System.Collections;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Framework.Localization;
using Amplitude.Mercury.Interop.AI;

namespace HumankindLLMBridge
{
    internal static class LocalizationResolver
    {
        private static string _desiredLanguage=string.Empty;
        private static bool _languageSwitchInProgress;
        private static float _lastLanguageCheckTime = -10f;

        public static string DesiredLanguage
        {
            get => _desiredLanguage;
            set => _desiredLanguage = string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
        }

        public static string GetCurrentLanguage()
        {
            try
            {
                var svc = Services.GetService<ILocalizationService>();
                return svc?.CurrentLanguage ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        public static void TickMainThreadEnsureLanguage(float nowRealtime)
        {
            if (string.IsNullOrEmpty(_desiredLanguage) || _languageSwitchInProgress)
                return;

            if (nowRealtime - _lastLanguageCheckTime < 2.0f)
                return;
            _lastLanguageCheckTime = nowRealtime;

            try
            {
                var svc = Services.GetService<ILocalizationService>();
                if (svc == null)
                    return;

                string current = svc.CurrentLanguage ?? string.Empty;
                if (string.Equals(current, _desiredLanguage, StringComparison.OrdinalIgnoreCase))
                    return;

                RequestSwitchLanguage(_desiredLanguage);
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Service not ready yet
            }
        }

        public static (bool Ok, string Message) RequestSwitchLanguage(string languageCode)
        {
            if (string.IsNullOrWhiteSpace(languageCode))
                return (false, "Language code cannot be empty.");

            string target = languageCode.Trim();
            _desiredLanguage = target;
            Plugin.StartMainThreadCoroutine(DoSwitchLanguageCoroutine(target));
            return (true, $"Queued in-game language switch to '{target}'.");
        }

        private static IEnumerator DoSwitchLanguageCoroutine(string targetLanguage)
        {
            _languageSwitchInProgress = true;
            try
            {
                var svc = Services.GetService<ILocalizationService>();
                if (svc != null)
                {
                    if (svc is Amplitude.Mercury.Interop.LocalizationManager mercuryLocMgr)
                    {
                        try
                        {
                            mercuryLocMgr.SetSavedLanguage(targetLanguage);
                        }
                        catch (Exception ex)
                        {
                            Plugin.Log?.LogWarning($"[Localization] SetSavedLanguage('{targetLanguage}') warning: {ex.Message}");
                        }
                    }

                    if (!string.Equals(svc.CurrentLanguage, targetLanguage, StringComparison.OrdinalIgnoreCase))
                    {
                        Plugin.Log?.LogInfo($"[Localization] Switching HUMANKIND language '{svc.CurrentLanguage}' -> '{targetLanguage}'...");
                        var loadEnum = svc.DoLoadLanguage(targetLanguage);
                        if (loadEnum != null)
                        {
                            while (loadEnum.MoveNext())
                                yield return loadEnum.Current;
                        }
                        Plugin.Log?.LogInfo($"[Localization] Active HUMANKIND language is now '{svc.CurrentLanguage}'.");
                    }
                }
            }
            finally
            {
                _languageSwitchInProgress = false;
            }
        }

        public static string Localize(StaticString key)
        {
            if (StaticString.IsNullOrEmpty(key))
                return string.Empty;

            var raw = key.ToString();
            try
            {
                var localized = LocalizationHelpers.Localize(key);
                if (!string.IsNullOrEmpty(localized) && !localized.StartsWith("%", StringComparison.Ordinal))
                    return localized;
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Fall through to service lookup or raw key
            }

            return LocalizeKey(raw, raw);
        }

        public static string LocalizeConstructible(StaticString key)
        {
            if (StaticString.IsNullOrEmpty(key))
                return string.Empty;

            var raw = key.ToString();
            try
            {
                var localized = LocalizationHelpers.LocalizeConstructible(key);
                if (!string.IsNullOrEmpty(localized) && !localized.StartsWith("%", StringComparison.Ordinal))
                    return localized;
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Fall through
            }

            return Localize(key);
        }

        public static string LocalizeKey(string key, string fallback = "")
        {
            if (string.IsNullOrEmpty(key))
                return fallback ?? string.Empty;

            try
            {
                var svc = Services.GetService<ILocalizationService>();
                if (svc != null && svc.IsLocalizationAvailable(key))
                {
                    var text = svc.Localize(key, fallback ?? key);
                    if (!string.IsNullOrEmpty(text))
                        return text;
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Non-fatal
            }

            return string.IsNullOrEmpty(fallback) ? key : fallback;
        }

        public static string LocalizeKeyWithParams(string key, string p0, float f0, string p1, float f1)
        {
            if (string.IsNullOrEmpty(key))
                return string.Empty;

            try
            {
                var svc = Services.GetService<ILocalizationService>();
                if (svc != null && svc.IsLocalizationAvailable(key))
                {
                    var param0 = new LocalizedStringParameter { StringValue = p0 ?? string.Empty, FloatValue = f0 };
                    var param1 = new LocalizedStringParameter { StringValue = p1 ?? string.Empty, FloatValue = f1 };
                    var text = svc.Localize(key, string.Empty, param0, param1);
                    if (!string.IsNullOrEmpty(text))
                        return text;
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Non-fatal; caller falls back to template substitution.
            }

            return string.Empty;
        }
    }
}
