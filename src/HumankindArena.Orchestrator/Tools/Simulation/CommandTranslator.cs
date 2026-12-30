using System.Diagnostics;
using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    internal static (string? Error, GameActionCommandDto? Cmd) TranslateToBridgeCommand(
        string callId,
        string lowerTool,
        Dictionary<string, string> args,
        EmpireCompleteHumanView view)
    {
        int worldW = Math.Max(1, view.Meta.WorldWidth);
        var p = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if ((lowerTool=="trade_buy" || PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion)) &&
            LiveOrderIntent.Check(lowerTool,args,view) is string intentError)
            return (intentError,null);
        var translated =
            TryTranslateEconomyAndSocietyCommand(callId, lowerTool, args, view, p, worldW) ??
            TryTranslateMilitaryCommand(callId, lowerTool, args, view, p, worldW) ??
            TryTranslateSpawnAndCultureCommand(callId, lowerTool, args, view, p, worldW);
        return translated ?? ($"ERROR [UnhandledTool]: Tool `{lowerTool}` could not be dispatched.", null);
    }

    /// <summary>
    /// Batch 2 (P0-B): single coordinate-resolution entry point for every tool.
    /// Accepts the schema pair <c>x</c>/<c>y</c>, the equivalent <c>column</c>/<c>row</c> pair, the optional
    /// <c>targetX</c>/<c>targetY</c> aliases and a direct <c>tileIndex</c> (plus the Bridge-compatible
    /// <c>targetTileIndex</c>/<c>targetTile</c>/<c>destinationTile*</c> aliases). A half-given pair is
    /// rejected explicitly instead of silently falling back to a different field.
    /// </summary>
    private static bool TryResolveCoordTileStatic(
        Dictionary<string, string> args,
        EmpireCompleteHumanView view,
        int worldW,
        out int tileIndex,
        out string? coordErr)
    {
        tileIndex = -1;
        coordErr = null;
        // Treat invalid input as an error even for actions that allow omitting coordinates.
        // Otherwise e.g. a malformed pair can found an outpost on the current tile.
        static (int? Number,string? Error) Read(Dictionary<string,string> source, params string[] names)
        {
            int? value = null;
            foreach (string name in names)
            {
                if (!source.ContainsKey(name)) continue;
                if (ToolSessionContext.TryParseOptionalInt(source,name) is not int component)
                    return (null,$"ERROR [InvalidCoordinates]: Supply an integer for `{name}` or omit it.");
                if (value is int prior && prior!=component)
                    return (null,"ERROR [ConflictingCoordinates]: Use one consistent position.");
                value=component;
            }
            return (value,null);
        }
        var (x,xErr)=Read(args,"x","targetX","column");
        var (y,yErr)=Read(args,"y","targetY","row");
        var (explicitTile,tileErr)=Read(args,"tileIndex","targetTileIndex","targetTile","destinationTileIndex","destinationTile");
        coordErr=xErr ?? yErr ?? tileErr;
        if (coordErr!=null) return false;
        if (x.HasValue!=y.HasValue)
        {
            coordErr="ERROR [IncompleteCoordinates]: Pass BOTH `x` and `y` together, or just `tileIndex`.";
            return false;
        }
        if (!x.HasValue && !explicitTile.HasValue) return false;
        if (x is int col && y is int row)
        {
            long position=(long)row*worldW+col;
            if (!ToolSessionContext.IsValidWorldCoord(col,row,view.Meta) || position>int.MaxValue)
            {
                coordErr=$"ERROR [OutOfBounds]: Coordinate `({col},{row})` is outside map bounds `x:[0..{view.Meta.WorldWidth - 1}], y:[0..{view.Meta.WorldHeight - 1}]`.";
                return false;
            }
            if (explicitTile is int requested && requested!=position)
            {
                coordErr="ERROR [ConflictingCoordinates]: Coordinates and tile index point to different positions.";
                return false;
            }
            tileIndex=(int)position;
            return true;
        }
        int index=explicitTile!.Value;
        if (index<0 || (view.Meta.WorldWidth>0 && view.Meta.WorldHeight>0 && index>=(long)worldW*view.Meta.WorldHeight))
        {
            coordErr="ERROR [OutOfBounds]: Tile index is outside this map.";
            return false;
        }
        tileIndex=index;
        return true;
    }

    /// <summary>
    /// Batch 2 (P0-B): tolerant target-entity resolution shared by the translators. The tool schema keeps
    /// its exact parameter names; a generic <c>targetId</c> fallback (the most common model slip) is accepted
    /// only when the primary name is absent, and conflicting values are rejected instead of silently picking one.
    /// Returns an error string when the aliases disagree.
    /// </summary>
    internal static string? TryResolveTargetEntityAlias(
        Dictionary<string, string> args,
        string primaryKey,
        string genericKey,
        out string value)
    {
        value = string.Empty;
        if (TryGetNonEmpty(args, primaryKey, out string primary))
        {
            value = primary;
            if (TryGetNonEmpty(args, genericKey, out string generic) &&
                !string.Equals(primary, generic, StringComparison.OrdinalIgnoreCase))
            {
                return $"ERROR [ConflictingTargetIds]: Both `{primaryKey}=\"{primary}\"` and `{genericKey}=\"{generic}\"` were passed with different values — pass only `{primaryKey}`.";
            }
            return null;
        }
        if (TryGetNonEmpty(args, genericKey, out string fallback))
        {
            value = fallback;
        }
        return null;
    }

    /// <summary>
    /// Normalizes LuxuryNN / StrategicNN / localized resource titles (e.g. "Luxury21", "Incense", "Strategic03")
    /// to the exact Amplitude.Mercury.Data.Simulation.ResourceType enum token ("Resource21", "Resource03").
    /// </summary>
    internal static string NormalizeSingleTradeResourceType(string rawResource, EmpireCompleteHumanView view, int otherEmpireIndex)
    {
        string trimmed = (rawResource ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed)) return string.Empty;

        // 1. Direct match against partner's live ExternalTrade offers (ResourceType, ResourceName, LocalizedName, or official English title)
        var rel = view.Diplomacy?.MajorRelations?.FirstOrDefault(r => r.OtherEmpireIndex == otherEmpireIndex);
        if (rel?.ExternalTrade?.Offers != null)
        {
            foreach (var o in rel.ExternalTrade.Offers)
            {
                string normId = OfficialEnglishLocalization.NormalizeInternalResourceId(o.ResourceName);
                string? title = OfficialEnglishLocalization.ResolveOfficialTitle(o.ResourceName, o.LocalizedName);
                if (trimmed.Equals(o.ResourceType, StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Equals(o.ResourceName, StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Equals(normId, StringComparison.OrdinalIgnoreCase) ||
                    trimmed.Equals(o.LocalizedName, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(title) && trimmed.Equals(title, StringComparison.OrdinalIgnoreCase)))
                {
                    if (!string.IsNullOrWhiteSpace(o.ResourceType))
                        return o.ResourceType;
                }
            }
        }

        // 2. Match against Empire Economy Resources (e.g. English title "Incense" -> "Luxury21" -> "Resource21")
        string candidate = trimmed;
        if (view.Economy?.Resources != null)
        {
            foreach (var r in view.Economy.Resources)
            {
                string normId = OfficialEnglishLocalization.NormalizeInternalResourceId(r.Name);
                string? title = OfficialEnglishLocalization.ResolveOfficialTitle(r.Name, r.LocalizedName);
                if (trimmed.Equals(r.LocalizedName, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(title) && trimmed.Equals(title, StringComparison.OrdinalIgnoreCase)))
                {
                    candidate = normId;
                    break;
                }
            }
        }

        // 3. Canonicalize LuxuryNN / StrategicNN / ResourceNN -> ResourceNN (2-digit zero-padded enum name)
        string digits = string.Empty;
        if (candidate.StartsWith("Luxury", StringComparison.OrdinalIgnoreCase))
            digits = candidate["Luxury".Length..].Trim();
        else if (candidate.StartsWith("Strategic", StringComparison.OrdinalIgnoreCase))
            digits = candidate["Strategic".Length..].Trim();
        else if (candidate.StartsWith("Resource", StringComparison.OrdinalIgnoreCase))
            digits = candidate["Resource".Length..].Trim();

        if (!string.IsNullOrEmpty(digits) && int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rNum) && rNum >= 1 && rNum <= 64)
            return $"Resource{rNum:D2}";

        return candidate;
    }

    private static bool PopulateDepositInvestmentParams(
        EmpireCompleteHumanView view,
        int tileIndex,
        Dictionary<string, string> p)
    {
        if (!PowerInvestorRules.Scoped(view))return false;
        var info=view.EraAndCulture.PowerInvestor;
        var choices=info.Deposits.FindAll(row=>row.TileIndex==tileIndex);
        if (choices.Count!=1 || !PowerInvestorRules.Ready(view,choices[0]))return false;
        var q=choices[0];
        p["tileIndex"]=tileIndex.ToString(CultureInfo.InvariantCulture);
        p["depositIndex"]=q.DepositIndex.ToString(CultureInfo.InvariantCulture);
        p["buyout"]=PowerInvestorRules.Builds(q.Outcome)?"true":"false";
        p["review"]=PowerInvestorRules.Review(info,q);
        return true;
    }

    // A live resource name must identify exactly one of this seller's rows.
    // A stale alias, ambiguous title or unrelated inventory entry cannot choose a row.
    private static string ResolveSellerResource(string input,TradePartnerStateDto seller)
    {
        if (string.IsNullOrWhiteSpace(input))return "";
        bool Is(string? name)=>string.Equals(input,name,StringComparison.OrdinalIgnoreCase);
        var ids=seller.Offers.Where(x=>Is(x.ResourceType)).Take(2).ToArray();
        if (ids.Length!=0)return ids.Length==1?ids[0].ResourceType:"";
        var aliases=seller.Offers.Where(x=>Is(x.ResourceName) || Is(x.LocalizedName) ||
            Is(OfficialEnglishLocalization.ResolveOfficialTitle(x.ResourceName,x.LocalizedName))).Take(2).ToArray();
        return aliases.Length==1?aliases[0].ResourceType:"";
    }

    internal static string NormalizeTradeResourceCsv(string rawCsv, EmpireCompleteHumanView view, int otherEmpireIndex)
    {
        var parts = rawCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join(",", parts.Select(tok => NormalizeSingleTradeResourceType(tok, view, otherEmpireIndex)));
    }
}
