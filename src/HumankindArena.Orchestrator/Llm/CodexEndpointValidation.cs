using System.Globalization;
using System.Text;
using System.Text.Json;

namespace HumankindArena.Orchestrator;

// Launch data is case-insensitive, but local dispatch uses one exact profile.
// Detect reserved route markers even before a later JSON entry can shadow them.
internal static class CodexEndpointValidation
{
    internal const string Model = "gpt-6.3-astra";
    private const string Provider = "codex-cli";
    private const string Host = "codex-cli.local";
    private const string Url = "http://" + Host + "/v1";

    internal static bool Exact(LlmEndpointProfile p) =>
        p.ProviderName == Provider && p.BaseUrl == Url && p.Model == Model &&
        p.ReasoningEffort == "max" && p.MaxOutputTokens == 221616 && !p.Stream && p.ParallelToolCalls &&
        p.RequestTimeoutSeconds == 1200 && p.MaxRetries == 1 && p.RequireServedModelMatch &&
        p.PerChunkIdleTimeoutSeconds == 180 && string.IsNullOrEmpty(p.ApiKey) &&
        p.AgyCliExecutablePath is null && p.ThinkingBudget is null && p.Temperature is null && p.RequestFields is null;

    // Detection is intentionally broader than acceptance. No normalized value
    // is ever used as a URL, provider, model name or credential.
    internal static bool Reserved(string? value)
    {
        if (string.IsNullOrEmpty(value)) return false;
        string normalized;
        try { normalized = Uri.UnescapeDataString(value).Normalize(NormalizationForm.FormKC); }
        catch (ArgumentException) { throw new InvalidDataException("Invalid endpoint text."); }
        string key = string.Concat(normalized.Where(char.IsAsciiLetterOrDigit));
        return key.Contains("codexcli", StringComparison.OrdinalIgnoreCase) ||
               key.Equals("codex", StringComparison.OrdinalIgnoreCase) ||
               key.Contains("gpt63astra", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool Claimed(LlmEndpointProfile p) =>
        Reserved(p.ProviderName) || Reserved(p.BaseUrl) || Reserved(p.Model) ||
        Uri.TryCreate(p.BaseUrl, UriKind.Absolute, out var uri) &&
        uri.Host.TrimEnd('.').Equals(Host, StringComparison.OrdinalIgnoreCase);

    private static readonly string[] Required = ["ProviderName", "BaseUrl", "Model", "ReasoningEffort",
        "MaxOutputTokens", "Stream", "ParallelToolCalls", "RequestTimeoutSeconds", "MaxRetries", "RequireServedModelMatch"];
    private static readonly string[] Optional = ["ApiKey", "PerChunkIdleTimeoutSeconds", "AgyCliExecutablePath",
        "Temperature", "ThinkingBudget", "RequestFields"];

    private static bool Marked(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.Array) return node.EnumerateArray().Any(Marked);
        if (node.ValueKind != JsonValueKind.Object) return false;
        foreach (var entry in node.EnumerateObject())
        {
            if (entry.Value.ValueKind == JsonValueKind.String &&
                (entry.Name.Equals("Model",StringComparison.OrdinalIgnoreCase) ||
                 entry.Name.Equals("ProviderName",StringComparison.OrdinalIgnoreCase) ||
                 entry.Name.Equals("BaseUrl",StringComparison.OrdinalIgnoreCase)) &&
                Reserved(entry.Value.GetString())) return true;
            if (Marked(entry.Value)) return true;
        }
        return false;
    }

    internal static void CheckSource(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true
        });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !Marked(root)) return;
        var sections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var slots = new HashSet<int>();
        bool found = false;
        foreach (var section in root.EnumerateObject())
        {
            bool defaults = section.Name.Equals(nameof(ArenaMatchConfig.DefaultModelProfile), StringComparison.OrdinalIgnoreCase);
            bool overrides = section.Name.Equals(nameof(ArenaMatchConfig.EmpireModelOverrides), StringComparison.OrdinalIgnoreCase);
            if (!defaults && !overrides)
            {
                if (Marked(section.Value)) throw new InvalidDataException("Misplaced Codex CLI profile.");
                continue;
            }
            if (!sections.Add(section.Name) || section.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Ambiguous Codex CLI section.");
            if (defaults) CheckProfile(section.Value);
            else foreach (var pair in section.Value.EnumerateObject())
            {
                if (!int.TryParse(pair.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int seat) ||
                    pair.Name != seat.ToString(CultureInfo.InvariantCulture) || !slots.Add(seat))
                    throw new InvalidDataException("Ambiguous Codex CLI seat.");
                CheckProfile(pair.Value);
            }
        }
        if (!found) throw new InvalidDataException("Misplaced Codex CLI route.");

        void CheckProfile(JsonElement profile)
        {
            if (profile.ValueKind!=JsonValueKind.Object) throw new InvalidDataException("Invalid endpoint profile.");
            if (!Marked(profile)) return;
            found = true;
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var field in profile.EnumerateObject())
                if (!keys.Add(field.Name)) throw new InvalidDataException("Duplicate Codex CLI field.");
            if (!Required.All(keys.Contains) || !keys.IsSubsetOf(Required.Concat(Optional)) ||
                !profile.EnumerateObject().Any(field => field.Value.ValueKind==JsonValueKind.String &&
                    field.Name.Equals("Model",StringComparison.OrdinalIgnoreCase) && field.Value.GetString()==Model))
                throw new InvalidDataException("Incomplete or unsupported Codex CLI profile.");
        }
    }
}
