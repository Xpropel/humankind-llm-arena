using System;
using System.Collections.Generic;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Framework.Options;
using Amplitude.Mercury.Data.GameOptions;
using Amplitude.Mercury.Options;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindLLMBridge
{
    internal static partial class SessionController
    {
        private static readonly string[] CoreLobbyOptionNames =
        {
            "GameOption_SlotCount",
            "GameOption_GameSpeed",
            "GameOption_WorldSize",
            "GameOption_GameDifficulty",
            "GameOption_EndGameConditions"
        };

        private static bool IsExcludedExtraLobbyOption(string name)
        {
            if (string.IsNullOrWhiteSpace(name) ||
                !name.StartsWith("GameOption_", StringComparison.Ordinal))
                return true;
            if (!StaticString.IsNullOrEmpty(GameOptionsManager.SeedOptionName) &&
                string.Equals(name, GameOptionsManager.SeedOptionName.ToString(), StringComparison.OrdinalIgnoreCase))
                return true;
            if (name.IndexOf("Cheat", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Debug", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Editor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Seed", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("God", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Sandbox", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Instant", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            if (name.IndexOf("_Test", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Test_", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.EndsWith("Test", StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }

        // A menu-only operator lookup for the five core SessionNewGameRequest inputs plus
        // selectable non-text, non-debug GameOptionDefinition entries valid for ExtraGameOptions.
        internal static bool TryLobbyChoices(out LobbyChoicesSnapshotDto choices)
        {
            choices = null;
            bool Idle() => MenuExitPolicy.Allows(GetStatus(), LlmTurnBarrierController.Enabled);
            if (!Idle()) return false;
            LobbyChoicesSnapshotDto response = null;
            if (!MainThreadWork.TryRun(() =>
            {
                if (!Idle()) return;
                var options = Services.GetService<IGameOptionsService>();
                var definitions = Databases.GetDatabase<GameOptionDefinition>(false);
                var rows = new List<LobbyOptionChoiceDto>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                void Read(string name, bool isCoreOption)
                {
                    if (string.IsNullOrWhiteSpace(name) || !seen.Add(name)) return;
                    var key = new StaticString(name);
                    IGameOption option = null;
                    string optionError = null;
                    try { option = options?.GetOption(key); }
                    catch (Exception ex) { optionError = ex.GetType().Name; }
                    var definition = option?.OptionDefinition;
                    if (definition == null && definitions != null) definitions.TryGetValue(key, out definition);
                    if (definition == null || definition.Name != key || definition is TextGameOptionDefinition ||
                        definition.States == null || definition.States.Length == 0) return;
                    var entries = new List<LobbyOptionValueDto>();
                    for (int index = 0; index < definition.States.Length; index++)
                    {
                        string value = definition.States[index].Value;
                        if (string.IsNullOrWhiteSpace(value)) continue;
                        string visibility;
                        try
                        {
                            if (option == null)
                                visibility = optionError != null ? "Unknown:" + optionError : "Unknown:OptionUnavailable";
                            else if (index >= option.StatesCount || option.GetState(index).Value != value)
                                visibility = "Unknown:StateMismatch";
                            else
                                visibility = option.GetStateVisibility(index).ToString();
                        }
                        catch (Exception ex)
                        {
                            visibility = "Unknown:" + ex.GetType().Name;
                        }
                        if (string.IsNullOrWhiteSpace(visibility))
                            visibility = "Unknown:EmptyVisibility";
                        entries.Add(new LobbyOptionValueDto { Value = value, Visibility = visibility });
                    }
                    if (entries.Count > 0)
                        rows.Add(new LobbyOptionChoiceDto
                        {
                            Name = name,
                            Current = option?.CurrentValue,
                            IsCoreOption = isCoreOption,
                            Values = entries
                        });
                }
                for (int i = 0; i < CoreLobbyOptionNames.Length; i++)
                    Read(CoreLobbyOptionNames[i], isCoreOption: true);
                if (definitions != null)
                {
                    GameOptionDefinition[] allDefs = null;
                    try { allDefs = definitions.GetValues(); }
                    catch (Exception ex)
                    {
                        Plugin.Log?.LogWarning($"[LobbyChoices] Failed to read GameOptionDefinition database: {ex.GetType().Name}");
                    }
                    if (allDefs != null)
                    {
                        var extraNames = new List<string>();
                        for (int i = 0; i < allDefs.Length; i++)
                        {
                            var def = allDefs[i];
                            if (def == null || StaticString.IsNullOrEmpty(def.Name) ||
                                def is TextGameOptionDefinition || def.States == null || def.States.Length == 0)
                                continue;
                            string name = def.Name.ToString();
                            if (seen.Contains(name) || IsExcludedExtraLobbyOption(name)) continue;
                            extraNames.Add(name);
                        }
                        extraNames.Sort(StringComparer.Ordinal);
                        for (int i = 0; i < extraNames.Count; i++)
                            Read(extraNames[i], isCoreOption: false);
                    }
                }
                if (rows.Count > 0 && Idle())
                    response = new LobbyChoicesSnapshotDto
                    {
                        PluginVersion = Plugin.PluginVersion,
                        Modules = Plugin.Modules,
                        Options = rows
                    };
            }, MainThreadWork.DefaultTimeoutMs, out _) || response == null || !Idle()) return false;
            choices = response;
            return true;
        }
    }
}
