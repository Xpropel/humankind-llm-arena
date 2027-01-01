using System.Text;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public enum ToolCardinalityKind
{
    ReadOnlyInspection,
    OncePerTurnTerminal,
    OncePerTurnGlobal,
    OncePerTargetPerTurn,
    RepeatableEditable
}

public sealed class ToolSpec
{
    public string Name { get; init; } = string.Empty;
    public bool IsFixedPanelTool { get; init; }
    public ToolCardinalityKind Cardinality { get; init; }
    // Historical UI bounds remain metadata for older catalogs. Only requests that
    // write private notes, report feedback, finish or load manuals get an additional quota.
    // Game input uses native legality, per-target rules and the player's round budget.
    public int MaxCallsPerTurn { get; init; } = 16;
    public bool UsesExtraQuota => Name is "read_manual" or "send_feedback" or "save_notes" or "end_turn";
    public bool QuotaReached(int priorCalls) => UsesExtraQuota && priorCalls>=MaxCallsPerTurn;
    public string TargetKeyParam { get; init; } = string.Empty;
    public string SecondaryKeyParam { get; init; } = string.Empty;
    public string ShortDescription { get; init; } = string.Empty;
    public IReadOnlyList<string> RequiredParameters { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ParameterNames { get; init; } = Array.Empty<string>();
    public object OpenAiDefinition { get; init; } = new();
}

public sealed class DynamicToolPaletteSnapshot
{
    public List<object> OpenAiTools { get; init; } = new();
    public List<string> ActiveToolNames { get; init; } = new();
    public Dictionary<string, string> ExcludedToolsWithReason { get; init; } = new();
}

/// <summary>
/// Two-Zone Dynamic Native OpenAI Function Tool Catalog with compact schemas and shared pre-flight
/// availability evaluation via ActionAvailabilityEvaluator:
///   - Zone A (12 Fixed Always-On HUD Tools): view_panel, read_manual, map_atlas, map_city, map_hex,
///     map_pins, map_route, battle_preview, inspect_definition, save_notes, send_feedback, and end_turn.
///   - Zone B (State-Gated Dynamic Action Tools): Only mounted when genuinely unlocked, affordable,
///     and executable right now, recording exact exclusion reasons for telemetry tuning.
/// </summary>
public static partial class TurnToolCatalog
{
    private static readonly Lazy<Dictionary<string, ToolSpec>> SpecsByName =
        new(BuildCatalog, isThreadSafe: true);

    public static IReadOnlyDictionary<string, ToolSpec> AllSpecs => SpecsByName.Value;

    public static bool TryGetSpec(string name, out ToolSpec spec)
    {
        string key = (name ?? string.Empty).Trim();
        if (SpecsByName.Value.TryGetValue(key, out spec!))
            return true;
        // Backward-compatible alias if model invokes legacy combined army_action
        if (key.Equals("army_action", StringComparison.OrdinalIgnoreCase))
            return SpecsByName.Value.TryGetValue("army_upkeep", out spec!);
        return false;
    }

    public static List<object> BuildDynamicToolsForState(
        EmpireCompleteHumanView view,
        IReadOnlySet<string> consumedOnceGlobal)
        => EvaluateDynamicPalette(view, consumedOnceGlobal).OpenAiTools;

    public static DynamicToolPaletteSnapshot EvaluateDynamicPalette(
        EmpireCompleteHumanView view,
        IReadOnlySet<string> consumedOnceGlobal)
    {
        var snap = new DynamicToolPaletteSnapshot();
        foreach (var spec in SpecsByName.Value.Values)
        {
            if (!spec.IsFixedPanelTool)
            {
                if (spec.Cardinality == ToolCardinalityKind.OncePerTurnGlobal &&
                    consumedOnceGlobal.Contains(spec.Name))
                {
                    snap.ExcludedToolsWithReason[spec.Name] = "ConsumedOnceThisTurn";
                    continue;
                }

                var (avail, reason) = ActionAvailabilityEvaluator.EvaluateToolAvailability(spec.Name, view);
                if (!avail)
                {
                    snap.ExcludedToolsWithReason[spec.Name] = reason;
                    continue;
                }
            }

            snap.OpenAiTools.Add(spec.Name=="use_affinity" && HasScopedAffinityMenu(view)?AffinityDefinition(spec,view):
                spec.Name=="view_panel"?PanelDefinition(spec,view):spec.OpenAiDefinition);
            snap.ActiveToolNames.Add(spec.Name);
        }
        return snap;
    }

    /// <summary>
    /// Round 14 (OPT 3.6): applies the per-seat `rename_entity` enum without duplicating every entity GUID
    /// inside `entityId.description`. Each distinct renamable GUID appears once in `entityId.enum`, while
    /// `entityId.description` summarizes per-kind target counts only. Never mutates <see cref="AllSpecs"/>.
    /// </summary>
    internal static void ApplyCompactRenameInput(DynamicToolPaletteSnapshot palette, EmpireCompleteHumanView view)
    {
        const string name = "rename_entity";
        int index = palette.ActiveToolNames.IndexOf(name);
        if (index < 0) return;
        var rows = EntityRename.Scoped(view)
            ? view.RenameChoices.Where(c => c != null && EntityRename.CanRenameKind(view, c.Kind)).ToList()
            : new List<EntityRenameChoiceDto>();
        if (rows.Count == 0)
        {
            palette.ExcludedToolsWithReason[name] = "NoOwnRenameTarget";
            palette.ActiveToolNames.RemoveAt(index);
            palette.OpenAiTools.RemoveAt(index);
            return;
        }
        var copy = JsonSerializer.SerializeToNode(palette.OpenAiTools[index])!;
        var fields = copy["function"]!["parameters"]!["properties"]!;
        fields["kind"]!["enum"] = JsonSerializer.SerializeToNode(rows.Select(x => x.Kind).Distinct().ToArray());
        fields["entityId"]!["enum"] = JsonSerializer.SerializeToNode(rows.Select(x => EntityRename.Id(x.EntityGuid)).Distinct().ToArray());
        string kindCounts = string.Join(", ", rows.GroupBy(x => x.Kind).Select(g => $"{g.Key}:{g.Count()}"));
        fields["entityId"]!["description"] = $"Own entityId ({kindCounts}); match kind & ID from your panels.";
        palette.OpenAiTools[index] = copy;
    }

    public static string FormatLiveCatalogMarkdownSummary()
    {
        var sb = new StringBuilder(2048);
        sb.AppendLine("### Auto-Generated Live Registered Tools (`TurnToolCatalog`)");
        sb.AppendLine("| Zone | Tool | Cardinality | Max/Turn | Parameters | Summary |");
        sb.AppendLine("|---|---|---|---:|---|---|");
        foreach (var s in SpecsByName.Value.Values)
        {
            string zone = s.IsFixedPanelTool ? "Zone A (Fixed)" : "Zone B (Dynamic)";
            string parms = s.ParameterNames.Count > 0 ? string.Join(", ", s.ParameterNames.Select(p => $"`{p}`")) : "—";
            sb.AppendLine($"| {zone} | `{s.Name}` | `{s.Cardinality}` | {(s.UsesExtraQuota?s.MaxCallsPerTurn.ToString():"player round budget")} | {parms} | {s.ShortDescription} |");
        }
        return sb.ToString().TrimEnd();
    }

    // All callers use the same argument shape. Invalid JSON never becomes a
    // valid zero-argument tool and duplicate keys never select the final value.
    internal static bool TryParseArguments(string toolName,string? argumentsJson,out Dictionary<string,string> result) =>
        TryReadToolObject(toolName,argumentsJson,out result,out _);

    internal static bool TryReadToolObject(string toolName,string? argumentsJson,
        out Dictionary<string,string> result,out string? repeatedParameter)
    {
        repeatedParameter=null;
        result=null!;
        if (string.IsNullOrWhiteSpace(argumentsJson))return false;
        static bool Unique(JsonElement node,out string? duplicate)
        {
            duplicate=null;
            if (node.ValueKind==JsonValueKind.Array)return node.EnumerateArray().All(item=>Unique(item,out _));
            if (node.ValueKind!=JsonValueKind.Object)return true;
            var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var item in node.EnumerateObject())
            {
                if (string.IsNullOrWhiteSpace(item.Name))return false;
                if (!keys.Add(item.Name))
                {
                    duplicate=item.Name;
                    return false;
                }
                if (!Unique(item.Value,out _))return false;
            }
            return true;
        }
        bool message=string.Equals(toolName?.Trim(),"send_message",StringComparison.OrdinalIgnoreCase);
        bool mapPing=string.Equals(toolName?.Trim(),"map_ping",StringComparison.OrdinalIgnoreCase);
        bool terminal=string.Equals(toolName?.Trim(),"end_turn",StringComparison.OrdinalIgnoreCase);
        try
        {
            using var parsed=JsonDocument.Parse(argumentsJson);
            var root=parsed.RootElement;
            if (root.ValueKind!=JsonValueKind.Object)return false;
            if (!Unique(root,out string? key))
            {
                // Never reflect arbitrary keys, values, nested paths or aliased tool names.
                if (key!=null && !string.IsNullOrWhiteSpace(toolName) && TryGetSpec(toolName,out var spec) && spec.Name==toolName)
                    repeatedParameter=spec.ParameterNames.FirstOrDefault(p=>p.Equals(key,StringComparison.OrdinalIgnoreCase));
                return false;
            }
            var args=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var property in root.EnumerateObject())
            {
                var value=property.Value;
                if (property.Name!=property.Name.Trim() || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                    return false;
                if (terminal && (property.Name!="summary" || value.ValueKind!=JsonValueKind.String))return false;
                if (mapPing)
                {
                    if (property.Name is "x" or "y" or "expectedOwner")
                    {
                        if (value.ValueKind!=JsonValueKind.Number || !value.TryGetInt32(out int n) || n<0 ||
                            n.ToString(System.Globalization.CultureInfo.InvariantCulture)!=value.GetRawText())return false;
                    }
                    else if (property.Name is not ("op" or "content" or "targetFilter" or "reference") ||
                        value.ValueKind!=JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))return false;
                }
                if (message)
                {
                    if (property.Name=="empireId")
                    {
                        if (value.ValueKind is not (JsonValueKind.String or JsonValueKind.Number))return false;
                    }
                    else if (property.Name is not ("subject" or "body") || value.ValueKind!=JsonValueKind.String ||
                        string.IsNullOrWhiteSpace(value.GetString()))return false;
                }
                string text=value.ValueKind==JsonValueKind.String ? value.GetString()! : value.GetRawText();
                if (!args.TryAdd(property.Name,text))return false;
            }
            if (message && (args.Count!=3 || !args.TryGetValue("empireId",out string? address) ||
                !int.TryParse(address,System.Globalization.NumberStyles.AllowLeadingSign,
                    System.Globalization.CultureInfo.InvariantCulture,out int target) || target< -1 ||
                target.ToString(System.Globalization.CultureInfo.InvariantCulture)!=address))return false;
            result=args;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            Console.Error.WriteLine($"[TurnToolCatalog] Invalid arguments for '{toolName}': {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    public static Dictionary<string,string> ParseArgumentsToStringMap(string toolName,string? argumentsJson) =>
        TryParseArguments(toolName,argumentsJson,out var parsed) ? parsed :
            throw new JsonException("Supply one JSON object with unique, nonempty argument names and valid values.");

    /// <summary>
    /// Composes the complete tool catalog from modular domain registrars under Tools/Catalog/.
    /// Add new tools inside their respective domain registrar file rather than a monolith.
    /// </summary>
    private static Dictionary<string, ToolSpec> BuildCatalog()
    {
        var list = new List<ToolSpec>();
        AddInspectionAndMetaTools(list);
        AddBattlePreviewTools(list);
        AddInspectionDefinitionTools(list);
        AddSettlementAndEconomyTools(list);
        AddMilitaryAndCombatTools(list);
        AddDiplomacyAndSocietyTools(list);
        return list.ToDictionary(s => s.Name, StringComparer.OrdinalIgnoreCase);
    }

    private static ToolSpec Make(
        string name,
        bool isFixed,
        ToolCardinalityKind cardinality,
        int maxCalls,
        string targetKey,
        string secondaryKey,
        string description,
        Dictionary<string, object> properties,
        string[] required,
        string? menuDescription = null)
    {
        var openAiObj = new Dictionary<string, object>
        {
            ["type"] = "function",
            ["function"] = new Dictionary<string, object>
            {
                ["name"] = name,
                ["description"] = menuDescription ?? description,
                ["parameters"] = new Dictionary<string, object>
                {
                    ["type"] = "object",
                    ["properties"] = properties,
                    ["required"] = required
                }
            }
        };

        return new ToolSpec
        {
            Name = name,
            IsFixedPanelTool = isFixed,
            Cardinality = cardinality,
            MaxCallsPerTurn = maxCalls,
            TargetKeyParam = targetKey,
            SecondaryKeyParam = secondaryKey,
            ShortDescription = description,
            RequiredParameters = required.ToArray(),
            ParameterNames = properties.Keys.ToList(),
            OpenAiDefinition = openAiObj
        };
    }

    private static Dictionary<string, object> Prop(string type, string description) => new()
    {
        ["type"] = type,
        ["description"] = description
    };

    private static Dictionary<string, object> PropEnum(string type, string description, string[] enumValues) => new()
    {
        ["type"] = type,
        ["enum"] = enumValues,
        ["description"] = description
    };
}
