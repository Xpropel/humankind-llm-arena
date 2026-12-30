using System;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Framework.Options;
using Amplitude.Mercury.Data.GameOptions;
using Amplitude.Mercury.Options;
using Amplitude.Mercury.UI;
using Amplitude.Mercury.UI.Helpers;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindLLMBridge
{
    internal static partial class MatchRulesExtractor
    {
        // Mirrors InGameOptionsWindow.ReserveGameOptionsGroups -> Bind -> LoadOptionItems
        // and OptionItem.Refresh. The world generator and arbitrary service entries have no route.
        private static void ExtractSessionOptions(MatchRulesSnapshotDto dto)
        {
            try
            {
                var svc = Services.GetService<IGameOptionsService>();
                var groups = AccessTools.Field(AccessTools.TypeByName("Amplitude.Mercury.UI.InGameOptionsWindow"), "OptionGroups")
                    ?.GetValue(null) as StaticString[];
                var data = AccessTools.Field(AccessTools.TypeByName("Amplitude.Mercury.UI.Utils"), "DataUtils")
                    ?.GetValue(null) as DataUtils;
                if (svc == null || groups == null || data == null)
                {
                    dto.Warnings.Add("SessionOptions.WindowUnavailable");
                    return;
                }
                void Read(StaticString key)
                {
                    if (StaticString.IsNullOrEmpty(key) || key == GameOptionsManager.SeedOptionName) return;
                    var option = svc.GetOption(key);
                    var def = option?.OptionDefinition;
                    if (def == null || !SessionOptionVisibility.IsVisibleSetting(key.ToString(), def.Name.ToString(),
                        GameOptionsManager.SeedOptionName.ToString(),
                        data.TryGetUIMapper<OptionUIMapper>(key, out var mapper) && mapper != null,
                        VisibilityHelper.IsShown(option.GetOptionVisibility()), def is TextGameOptionDefinition)) return;
                    dto.VisibleSessionOptions[key.ToString()] = option.CurrentValue;
                }
                foreach (var group in groups)
                {
                    if (!SessionOptionVisibility.IsGameplayGroup(group.ToString(), LobbyScreen.GameDifficultyGroupName.ToString(),
                        LobbyScreen.PaceOptionsGroupName.ToString())) continue;
                    if (!data.TryGetUIMapper<OptionsGroupUIMapper>(group, out var map) || map == null) continue;
                    Read(map.HeaderOptionName);
                    if (map.OptionName != null) foreach (var key in map.OptionName) Read(key);
                }
                if (dto.VisibleSessionOptions.Count == 0) dto.Warnings.Add("SessionOptions.NoneVisible");
            }
            catch (Exception ex) { dto.Warnings.Add("SessionOptions." + ex.GetType().Name); }
        }
    }
}
