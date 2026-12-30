using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

internal sealed record LobbyChoicesValidationResult(bool IsValid, IReadOnlyList<string> Errors)
{
    internal string FormatSummary() => string.Join(" | ", Errors);
}

internal static class LobbyChoicesValidator
{
    internal const string OptionSlotCount = "GameOption_SlotCount";
    internal const string OptionGameSpeed = "GameOption_GameSpeed";
    internal const string OptionWorldSize = "GameOption_WorldSize";
    internal const string OptionDifficulty = "GameOption_GameDifficulty";
    internal const string OptionEndGameConditions = "GameOption_EndGameConditions";

    private static readonly HashSet<string> CoreOptionNames = new(StringComparer.Ordinal)
    {
        OptionSlotCount,
        OptionGameSpeed,
        OptionWorldSize,
        OptionDifficulty,
        OptionEndGameConditions
    };

    // Strict fail-closed allowlist of visibly selectable native option states.
    // Any null, blank, Unknown*, compound Hidden/Disabled, or unrecognized token is rejected.
    // Confirmed against live-r49-lobby-choices.json: native returns 'Default' (232) and 'Invalid' (3);
    // 'Invalid' (e.g. WorldSize=Tiny, PercentageOfLandmassOverWater=10/20) fails closed.
    private static readonly HashSet<string> VisibleTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "Visible", "Normal", "Default", "Enabled"
    };

    internal static async Task RequireValidAsync(BridgeApiClient bridge, SessionNewGameRequest? req, CancellationToken ct)
    {
        var lobbyChoices = await bridge.GetLobbyChoicesAsync(ct);
        var validation = ValidateRequest(req, lobbyChoices);
        if (!validation.IsValid)
            throw new InvalidDataException($"New-game lobby validation failed: {validation.FormatSummary()}");
    }

    internal static bool HasExplicitOverrides(SessionNewGameRequest? req)
    {
        if (req == null) return false;
        return req.SlotCount.HasValue
            || req.GameSpeed != null
            || req.WorldSize != null
            || req.Difficulty != null
            || req.EndGameConditions != null
            || (req.ExtraGameOptions != null && req.ExtraGameOptions.Count > 0);
    }

    internal static bool IsVisibleState(LobbyOptionValueDto? value)
    {
        if (value == null || string.IsNullOrWhiteSpace(value.Value) || string.IsNullOrWhiteSpace(value.Visibility))
            return false;
        int tokenCount = 0;
        foreach (string part in value.Visibility.Split(','))
        {
            string token = part.Trim();
            if (token.Length == 0)
                continue;
            tokenCount++;
            if (!VisibleTokens.Contains(token))
                return false;
        }
        return tokenCount > 0;
    }

    internal static LobbyChoicesValidationResult ValidateRequest(
        SessionNewGameRequest? req,
        LobbyChoicesSnapshotDto? choices)
    {
        var errors = new List<string>();
        if (req == null)
        {
            errors.Add("New-game request is null.");
            return new LobbyChoicesValidationResult(false, errors);
        }

        if (req.SlotCount.HasValue && req.SlotCount.Value <= 0)
            errors.Add($"Invalid SlotCount={req.SlotCount.Value}: must be positive.");
        CheckNotWhitespace(errors, "GameSpeed", req.GameSpeed);
        CheckNotWhitespace(errors, "WorldSize", req.WorldSize);
        CheckNotWhitespace(errors, "Difficulty", req.Difficulty);
        CheckNotWhitespace(errors, "EndGameConditions", req.EndGameConditions);

        if (req.ExtraGameOptions != null)
        {
            foreach (var kv in req.ExtraGameOptions)
            {
                if (string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value))
                {
                    errors.Add($"Invalid ExtraGameOptions entry '{kv.Key}'='{kv.Value}': key and value must be non-empty.");
                    continue;
                }
                if (!kv.Key.StartsWith("GameOption_", StringComparison.Ordinal))
                {
                    errors.Add($"Invalid ExtraGameOptions key '{kv.Key}': must start with 'GameOption_'.");
                    continue;
                }
                if (CoreOptionNames.Contains(kv.Key))
                {
                    errors.Add($"Duplicate core option '{kv.Key}' in ExtraGameOptions: use the typed field on SessionNewGameRequest instead.");
                }
            }
        }

        if (choices?.Options == null || choices.Options.Count == 0)
        {
            if (HasExplicitOverrides(req))
                errors.Add("Native lobby choices snapshot is unavailable; cannot validate explicit new-game overrides.");
            return new LobbyChoicesValidationResult(errors.Count == 0, errors);
        }

        var byName = new Dictionary<string, LobbyOptionChoiceDto>(StringComparer.Ordinal);
        foreach (var opt in choices.Options)
        {
            if (opt == null || string.IsNullOrWhiteSpace(opt.Name)) continue;
            byName[opt.Name] = opt;
        }

        if (req.SlotCount.HasValue && req.SlotCount.Value > 0)
            ValidateAgainstOption(errors, "SlotCount", OptionSlotCount,
                req.SlotCount.Value.ToString(CultureInfo.InvariantCulture), byName);
        if (!string.IsNullOrWhiteSpace(req.GameSpeed))
            ValidateAgainstOption(errors, "GameSpeed", OptionGameSpeed, req.GameSpeed, byName);
        if (!string.IsNullOrWhiteSpace(req.WorldSize))
            ValidateAgainstOption(errors, "WorldSize", OptionWorldSize, req.WorldSize, byName);
        if (!string.IsNullOrWhiteSpace(req.Difficulty))
            ValidateAgainstOption(errors, "Difficulty", OptionDifficulty, req.Difficulty, byName);
        if (!string.IsNullOrWhiteSpace(req.EndGameConditions))
            ValidateAgainstOption(errors, "EndGameConditions", OptionEndGameConditions, req.EndGameConditions, byName);

        if (req.ExtraGameOptions != null)
        {
            foreach (var kv in req.ExtraGameOptions)
            {
                if (string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value) ||
                    !kv.Key.StartsWith("GameOption_", StringComparison.Ordinal) || CoreOptionNames.Contains(kv.Key))
                    continue;
                ValidateAgainstOption(errors, $"ExtraGameOptions[{kv.Key}]", kv.Key, kv.Value, byName);
            }
        }

        return new LobbyChoicesValidationResult(errors.Count == 0, errors);
    }

    private static void CheckNotWhitespace(List<string> errors, string field, string? value)
    {
        if (value != null && string.IsNullOrWhiteSpace(value))
            errors.Add($"Invalid {field}: value must not be empty or whitespace (omit/null to keep native default).");
    }

    private static void ValidateAgainstOption(
        List<string> errors,
        string fieldLabel,
        string optionName,
        string requestedValue,
        Dictionary<string, LobbyOptionChoiceDto> byName)
    {
        if (!byName.TryGetValue(optionName, out var option))
        {
            var known = byName.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
            errors.Add($"Unknown {fieldLabel} option '{optionName}'. Available native options: [{string.Join(", ", known)}].");
            return;
        }

        var allValues = option.Values ?? new List<LobbyOptionValueDto>();
        var visibleValues = new List<string>();
        var seenVisible = new HashSet<string>(StringComparer.Ordinal);
        LobbyOptionValueDto? exactMatch = null;
        foreach (var entry in allValues)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.Value)) continue;
            bool visible = IsVisibleState(entry);
            if (visible && seenVisible.Add(entry.Value))
                visibleValues.Add(entry.Value);
            if (string.Equals(entry.Value, requestedValue, StringComparison.Ordinal) &&
                (exactMatch == null || (!IsVisibleState(exactMatch) && visible)))
                exactMatch = entry;
        }

        if (exactMatch == null)
        {
            errors.Add($"Invalid {fieldLabel}='{requestedValue}' for '{optionName}'. Valid native visible values: [{string.Join(", ", visibleValues)}].");
            return;
        }

        if (!IsVisibleState(exactMatch))
        {
            errors.Add($"Unavailable {fieldLabel}='{requestedValue}' for '{optionName}' (native Visibility='{exactMatch.Visibility}'). Valid native visible values: [{string.Join(", ", visibleValues)}].");
        }
    }
}
