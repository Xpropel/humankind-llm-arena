using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>Names are untrusted player data. Keep the local text intact and treat an official
/// translation as another spelling, never as a replacement for the source or a unique ID.</summary>
public static class MapIdentity
{
    private static readonly JsonSerializerOptions LabelJson = new() { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    private static string Quote(string text)
    {
        string literal = JsonSerializer.Serialize(text, LabelJson);
        // The same literal appears in Markdown, single-line prompts and pipe-delimited panels.
        // Escape formatting controls even on runtimes whose JSON encoder permits them.
        var result = new System.Text.StringBuilder(literal.Length);
        foreach (char c in literal)
        {
            if (c is '`' or '*' or '#' or '[' or ']' or '|' or '%' or '<' or '>' or '\u2028' or '\u2029' ||
                char.GetUnicodeCategory(c) == UnicodeCategory.Format)
                result.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
            else result.Append(c);
        }
        return result.ToString();
    }

    public static string Name(string? raw, string? fallback = null)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback ?? "Unknown";
        // Preserve the legacy label for plain one-word Latin toponyms (e.g. Tik'al).
        // Everything with whitespace, markup, non-Latin text or controls is a JSON literal.
        if (raw.Length <= 64 && char.IsLetter(raw[0]) && raw.All(c => c is '\'' or '-' or '’' ||
            char.IsLetter(c) && c <= '\u024f' || c is >= '\u1e00' and <= '\u1eff' && char.IsLetter(c)))
            return raw;
        string? english = OfficialEnglishLocalization.PlaceTranslation(raw.Trim());
        return string.IsNullOrWhiteSpace(english) || english.Equals(raw.Trim(), StringComparison.OrdinalIgnoreCase)
            ? Quote(raw) : $"{Quote(raw)} / English={Quote(english)}";
    }

    public static bool Matches(string? raw, string query)
    {
        if (string.IsNullOrWhiteSpace(raw) || string.IsNullOrWhiteSpace(query)) return false;
        static bool Same(string x,string y) => string.Equals(x.Trim(), y.Trim(), StringComparison.OrdinalIgnoreCase);
        if (Same(raw,query)) return true;
        string? alias = OfficialEnglishLocalization.PlaceTranslation(raw.Trim());
        if (!string.IsNullOrEmpty(alias) && Same(alias, query)) return true;
        if (!query.StartsWith('"')) return false;
        // Permit copying either quoted field or the entire bilingual label from the panel.
        return Same(Quote(raw),query) || Same(Name(raw),query) || alias != null && Same(Quote(alias),query);
    }

    public const string Ambiguous = "ERROR: Ambiguous place name or ID. Use the unique numeric cityId or Terr#<number> from the current view.";
    public const string Missing = "ERROR: No matching controlled settlement. Use a current cityId or its exact name.";

    public static SettlementCompleteState? OwnCity(EmpireCompleteHumanView view, string? input, out bool ambiguous)
    {
        string query = input?.Trim() ?? "";
        bool numeric = ulong.TryParse(query.AsSpan(query.StartsWith('#') ? 1 : 0), NumberStyles.None, CultureInfo.InvariantCulture, out ulong id);
        var rows = view.Settlements.Where(s => numeric ? id > 0 && s.SettlementGuid == id : Matches(s.Name, query)).Take(2).ToArray();
        ambiguous = rows.Length > 1;
        return rows.Length == 1 ? rows[0] : null;
    }

    public static List<TerritoryCompleteState> ExploredLand(EmpireCompleteHumanView view)
    {
        var seen=LiveMapDatabase.BuildHexLookup(view).Values.Where(h=>!h.IsWater)
            .Select(h=>h.TerritoryIndex).ToHashSet();
        return view.Map.ExploredTerritories.Where(t=>t!=null && seen.Contains(t.TerritoryIndex)).ToList();
    }

    public static bool Unclaimed(TerritoryCompleteState t) =>
        t.Claimed != true && (t.OwnerEmpireIndex == -1 || (t.OwnerEmpireIndex == null && t.Claimed == false));

    public static string Owner(TerritoryCompleteState t, bool compact = false) =>
        Unclaimed(t) ? "Unclaimed" : t.OwnerEmpireIndex >= 0 ? (compact ? $"E{t.OwnerEmpireIndex}" : $"Empire #{t.OwnerEmpireIndex}") :
        t.Claimed == true ? "Unknown (claimed)" : "Unknown";

    public static string Status(TerritoryCompleteState t) =>
        !(t.OwnerEmpireIndex >= 0) || string.IsNullOrWhiteSpace(t.SettlementStatus) ? "Unknown" : t.SettlementStatus;
}

public static partial class LiveMapDatabase
{
    // map_city and its live cursor must agree before issuing an engine read. A city can
    // cover many territories, so deduplicate repeated visible city names by entity ID.
    public static (SettlementCompleteState? Own, TerritoryCompleteState? Area, bool Ambiguous) ResolveMapCity(
        EmpireCompleteHumanView view, string? input)
    {
        string query = input?.Trim() ?? "";
        if (query.Length == 0) return default;
        bool explicitArea = query.StartsWith("Terr#", StringComparison.OrdinalIgnoreCase);
        bool number = ulong.TryParse(query.AsSpan(explicitArea ? 5 : query.StartsWith('#') ? 1 : 0).Trim(),
            NumberStyles.None, CultureInfo.InvariantCulture, out ulong id);
        if (explicitArea && !number) return default;

        bool ambiguous = false;
        var own = explicitArea ? null : MapIdentity.OwnCity(view, query, out ambiguous);
        if (ambiguous || (number && own != null)) return (own, null, ambiguous);
        TerritoryCompleteState? area = null;
        var foreign = new List<TerritoryCompleteState>();
        var territories = view.Map.ExploredTerritories;
        if (!explicitArea)
        {
            var hexes = BuildHexLookup(view);
            foreach (var row in territories)
            {
                if (!ForeignCenterObserved(view,row,hexes)) continue;
                if (number ? row.SettlementGuid == id : MapIdentity.Matches(row.SettlementName, query))
                    foreign.Add(row);
            }
            if (foreign.Count > 0)
            {
                if (own != null || foreign.Any(row => row.SettlementGuid != foreign[0].SettlementGuid))
                    return (null, null, true);
                area = foreign.OrderByDescending(t => HasVisibleSettlementCenter(t, hexes))
                    .ThenBy(t => t.TerritoryIndex).First();
                if (number) return (null, area, false);
            }
        }
        if (number && id <= int.MaxValue)
        {
            var owners = view.Settlements.Where(s => s.MainTerritoryIndex == (int)id ||
                s.AttachedTerritoryIndices.Contains((int)id)).Take(2).ToArray();
            if (owners.Length > 0) return (owners.Length == 1 ? owners[0] : null, null, owners.Length > 1);
        }
        foreach (var row in territories.Where(t => number ? t.TerritoryIndex >= 0 && (ulong)t.TerritoryIndex == id
                                                          : MapIdentity.Matches(t.Name, query)))
        {
            if (own != null)
            {
                if (own.MainTerritoryIndex == row.TerritoryIndex || own.AttachedTerritoryIndices.Contains(row.TerritoryIndex)) continue;
                return (null, null, true);
            }
            if (area != null && area.TerritoryIndex != row.TerritoryIndex) return (null, null, true);
            area = row;
        }
        return (own, area, false);
    }
}
