using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    public static bool TryFormatBuiltDistrictsPanel(EmpireCompleteHumanView view, string? targetId, out string panelText)
    {
        panelText = string.Empty;
        if (view == null || string.IsNullOrWhiteSpace(targetId))
            return false;

        string raw = targetId.Trim();
        string cityQuery;
        string suffix;
        if (raw.StartsWith('"'))
        {
            int end = 1;
            for (; end < raw.Length; end++)
            {
                if (raw[end] == '\\') { end++; continue; }
                if (raw[end] == '"') break;
            }
            if (end >= raw.Length) return false;
            string rest = raw[(end + 1)..].Trim();
            if (!rest.StartsWith(':')) return false;
            cityQuery = raw[..(end + 1)];
            suffix = rest[1..].Trim();
        }
        else
        {
            int split = raw.LastIndexOf(':');
            if (split <= 0) return false;
            cityQuery = raw[..split].Trim();
            suffix = raw[(split + 1)..].Trim();
        }

        if (!suffix.Equals("built_districts", StringComparison.OrdinalIgnoreCase) &&
            !suffix.Equals("district_ids", StringComparison.OrdinalIgnoreCase))
            return false;

        var city = MapIdentity.OwnCity(view, cityQuery, out bool ambiguous);
        if (ambiguous)
        {
            panelText = MapIdentity.Ambiguous;
            return true;
        }
        if (city == null)
        {
            panelText = MapIdentity.Missing;
            return true;
        }

        panelText = FormatBuiltDistrictsPanel(view, city);
        return true;
    }

    public static string FormatBuiltDistrictsPanel(EmpireCompleteHumanView view, SettlementCompleteState city)
    {
        if (city == null) return MapIdentity.Missing;

        string cityName = MapIdentity.Name(city.Name, $"Settlement_{city.SettlementGuid}");
        var hexMap = view != null ? LiveMapDatabase.BuildHexLookup(view) : new Dictionary<int, HexTileCompleteState>();
        var quarters = (city.Districts ?? new List<DistrictCompleteState>())
            .Where(d => d != null && string.Equals(d.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase))
            .OrderBy(d => d.IsMainBorough ? 0 : (d.IsAdministrative ? 1 : 2))
            .ThenBy(d => d.TileIndex)
            .ThenBy(d => d.DistrictGuid)
            .ToList();

        var sb = new StringBuilder(Math.Max(512, quarters.Count * 140));
        sb.AppendLine($"## Built Districts — {cityName} (`cityId={city.SettlementGuid}`, Status=`{city.Status}`, BuiltQuarters=`{quarters.Count}`)");
        sb.AppendLine($"- *Inspect a district*: `view_panel(tab=\"cities\", targetId=\"{city.SettlementGuid}:district_props:<districtId>\")` | `view_panel(tab=\"cities\", targetId=\"{city.SettlementGuid}:fortification:<districtId>\")`");
        sb.AppendLine("- *Note*: `FortLevel` is the city/wall fortification tier inherited by fortified districts (not per-district `CombatFortificationBonus`); inspect `district_props` or `fortification` for combat bonus & wall integrity.");

        if (quarters.Count == 0)
        {
            sb.AppendLine("- No built extension districts observed in this settlement.");
            return sb.ToString().TrimEnd();
        }

        foreach (var d in quarters)
        {
            string idTag = d.DistrictGuid > 0UL
                ? $"districtId={d.DistrictGuid.ToString(CultureInfo.InvariantCulture)}"
                : "districtId=Unknown";
            int tIdx = d.TileIndex >= 0 && hexMap.TryGetValue(d.TileIndex, out var hx)
                ? hx.TerritoryIndex
                : city.MainTerritoryIndex;
            string terrTag = tIdx >= 0 ? $" [Terr#{tIdx}]" : string.Empty;
            string name = OfficialEnglishLocalization.FormatDefinitionLabel(d.LocalizedName, d.DefinitionName);
            var roleTags = new List<string>(2);
            if (d.IsMainBorough) roleTags.Add("MainBorough");
            if (d.IsAdministrative) roleTags.Add("Admin");
            string rolePart = roleTags.Count > 0 ? $" [{string.Join(",", roleTags)}]" : string.Empty;
            string status = string.IsNullOrWhiteSpace(d.Status) ? "Unknown" : d.Status;
            string fort = d.FortificationLevel.HasValue
                ? $"{d.FortificationLevel.Value.ToString(CultureInfo.InvariantCulture)}{(d.IsFortified ? " (Fortified)" : string.Empty)}"
                : (d.IsFortified ? "Fortified" : "NotFortified");

            var extras = new List<string>(3);
            if (d.HealthRatio is >= 0f and < 0.999f)
                extras.Add($"Health=`{(d.HealthRatio.Value * 100f).ToString("0.#", CultureInfo.InvariantCulture)}%`");
            if (!string.IsNullOrWhiteSpace(d.InactiveFlags) && !d.InactiveFlags.Equals("None", StringComparison.OrdinalIgnoreCase))
                extras.Add($"Inactive=`{d.InactiveFlags}`");
            string liveOut = LiveMapDatabase.FormatFimsCompact(d.Yields);
            if (!string.Equals(liveOut, "Unknown", StringComparison.Ordinal))
                extras.Add($"LiveOut=`{liveOut}`");
            string extraPart = extras.Count > 0 ? " | " + string.Join(", ", extras) : string.Empty;

            sb.AppendLine($"- `{idTag}` | `({d.Column},{d.Row})`{terrTag} **{name}**{rolePart} | Status=`{status}` | FortLevel=`{fort}`{extraPart}");
        }

        return sb.ToString().TrimEnd();
    }
}
