using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// Batch 2 (P0-B): static ability -> target contract for <c>use_affinity</c>.
/// HUMANKIND fixes the target parameter per Culture Affinity ability; the tool schema keeps the five
/// flat target parameters for backward compatibility (static schema, identical for all four empires),
/// so the contract is expressed here as a hard structural precheck + an explicit error message.
/// No dynamic per-empire enum/description and no <c>enabled</c> parameter are introduced.
/// </summary>
public sealed partial class SimulationOrderToolHandler
{
    internal const string AffinityAgrarian = "agrarian_steal_pop";
    internal const string AffinityBuilder = "builder_industry_mode";
    internal const string AffinityScientist = "scientist_science_mode";
    internal const string AffinityMilitarist = "militarist_raise_militia";
    internal const string AffinityAesthete = "aesthete_culture_bomb";
    internal const string AffinityExpansionist = "expansionist_annex";
    internal const string AffinityMerchant = "merchant_power_investor";

    /// <summary>Canonical ability keys accepted by <c>use_affinity</c> (ordered for tool-facing copy).</summary>
    internal static readonly IReadOnlyList<string> AffinityAbilityKeys = new[]
    {
        AffinityAgrarian, AffinityBuilder, AffinityScientist, AffinityMilitarist,
        AffinityAesthete, AffinityExpansionist, AffinityMerchant
    };

    /// <summary>Target kind required by an ability: "city" | "territory" | "army" | "deposit".</summary>
    internal static string GetAffinityTargetKind(string ability)
    {
        switch ((ability ?? string.Empty).Trim().ToLowerInvariant())
        {
            case AffinityAgrarian:
            case AffinityBuilder:
            case AffinityScientist:
            case AffinityMilitarist:
                return "city";
            case AffinityAesthete:
                return "territory";
            case AffinityExpansionist:
                return "army";
            case AffinityMerchant:
                return "deposit";
            default:
                return string.Empty;
        }
    }

    internal static bool IsKnownAffinityAbility(string ability) =>
        !string.IsNullOrEmpty(GetAffinityTargetKind(ability));

    private static string AffinityTargetParamName(string kind) => kind switch
    {
        "city" => "cityId",
        "territory" => "territoryId",
        "army" => "armyId",
        _ => "x,y"
    };

    /// <summary>
    /// Translates <c>use_affinity</c>. Merchant Power Investor is routed to <c>invest_resource_deposit</c>
    /// (deposit coordinates only); all other abilities keep <c>use_affinity_ability</c> with exactly one
    /// Bridge target parameter. Wrong/extra target parameters are rejected immediately with a fix-it message
    /// instead of surfacing as a raw engine <c>Invalid</c> after the HTTP round-trip.
    /// </summary>
    private static (string? Error, string? BridgeAction) TranslateUseAffinityCommand(
        Dictionary<string, string> args,
        EmpireCompleteHumanView view,
        Dictionary<string, string> p,
        int worldW)
    {
        string rawAbility = (args.GetValueOrDefault("ability") ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(rawAbility))
            return ($"ERROR [MissingAffinityAbility]: `ability` is required for `use_affinity`. Valid abilities: `{string.Join("`, `", AffinityAbilityKeys)}`.", null);
        string ability = rawAbility.ToLowerInvariant();
        // Legacy Batch 1 alias: `ability="develop_deposit"` meant Merchant Power Investor.
        if (ability.Equals("develop_deposit", StringComparison.OrdinalIgnoreCase))
            ability = AffinityMerchant;
        if (!IsKnownAffinityAbility(ability))
            return ($"ERROR [UnknownAffinityAbility]: `{rawAbility}` is not a Culture Affinity ability. Valid abilities: `{string.Join("`, `", AffinityAbilityKeys)}` (your current Affinity=`{view.EraAndCulture.AffinityOrientation}`).", null);

        bool hasCity = TryGetNonEmpty(args, "cityId", out _);
        bool hasTerritory = TryGetNonEmpty(args, "territoryId", out _) || TryGetNonEmpty(args, "territoryIndex", out _);
        bool hasArmy = TryGetNonEmpty(args, "armyId", out _);
        bool hasCoords = TryGetCoordinateArguments(args);

        if (ability == AffinityMerchant)
        {
            var wrongMerchant = new List<string>(3);
            if (hasCity) wrongMerchant.Add("cityId");
            if (hasTerritory) wrongMerchant.Add("territoryId");
            if (hasArmy) wrongMerchant.Add("armyId");
            if (wrongMerchant.Count > 0)
            {
                return ($"ERROR [WrongAffinityTargetParam]: `{AffinityMerchant}` (Merchant Power Investor) invests a **Resource Deposit hex** — pass deposit `x` and `y` ONLY and DROP `{string.Join("`/`", wrongMerchant)}`. The other target parameters are ignored by the engine and would only mask the real problem.", null);
            }
            if (!TryResolveCoordTileStatic(args, view, worldW, out int merchantTile, out string? merchantCoordErr))
                return (merchantCoordErr ?? "ERROR [MissingCoordinates]: `use_affinity(ability=\"merchant_power_investor\")` requires integer deposit coordinates `x` and `y` (query `map_pins(type=\"luxuries\")` or `map_pins(type=\"strategics\")`; `develop_deposit(x,y)` also works).", null);
            if (!PopulateDepositInvestmentParams(view, merchantTile, p))
                return (InvestmentPanel.Unavailable(view,merchantTile),null);
            return (null, "invest_resource_deposit");
        }

        string kind = GetAffinityTargetKind(ability);
        string expectedParam = AffinityTargetParamName(kind);
        var wrong = new List<string>(3);
        if (kind != "city" && hasCity) wrong.Add("cityId");
        if (kind != "territory" && hasTerritory) wrong.Add("territoryId");
        if (kind != "army" && hasArmy) wrong.Add("armyId");
        if (hasCoords) wrong.Add("x,y");
        if (wrong.Count > 0)
        {
            string abilityHint = kind switch
            {
                "city" => "targets an own City (`cityId`) for its modes/population steal",
                "territory" => "targets a **Territory** (integer `territoryId`) — NOT a city",
                "army" => "targets an own unlocked **Army** (`armyId`) standing on a foreign Outpost/Administrative Center",
                _ => "targets a deposit hex"
            };
            return ($"ERROR [WrongAffinityTargetParam]: `{ability}` {abilityHint}. Drop `{string.Join("`/`", wrong)}` and pass `{expectedParam}` only (the engine maps ONE target parameter per ability).", null);
        }

        switch (kind)
        {
            case "city":
            {
                args.TryGetValue("cityId", out string? cityId);
                p["settlementGuid"] = (cityId ?? string.Empty).Trim();
                break;
            }
            case "territory":
            {
                string rawTerr = (args.GetValueOrDefault("territoryId") ?? args.GetValueOrDefault("territoryIndex") ?? string.Empty).Trim();
                if (!int.TryParse(rawTerr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int terrIdx) || terrIdx < 0)
                {
                    return ($"ERROR [InvalidTerritoryId]: `aesthete_culture_bomb` targets a **Territory** (Cultural Blitz) — pass integer `territoryId` (e.g. `{FirstOwnOrExploredTerritorySample(view)}`), not `cityId`/text.", null);
                }
                p["territoryIndex"] = terrIdx.ToString(CultureInfo.InvariantCulture);
                break;
            }
            case "army":
            {
                args.TryGetValue("armyId", out string? armyId);
                p["armyGuid"] = (armyId ?? string.Empty).Trim();
                if (view.EraAndCulture.AffinityTargets!=null && ulong.TryParse(p["armyGuid"],out ulong id))
                {
                    var actor=view.Military.OwnArmies.Find(a=>a.ArmyGuid==id && a.OwnerEmpireIndex==view.Meta.EmpireIndex);
                    if(actor!=null)
                    {
                        p["expectedOrigin"]=actor.TileIndex.ToString(CultureInfo.InvariantCulture);
                        p["expectedState"]=actor.State;
                    }
                }
                break;
            }
        }

        p["ability"] = ability;
        return (null, "use_affinity_ability");
    }

    private static string FirstOwnOrExploredTerritorySample(EmpireCompleteHumanView view)
    {
        var own = view.Map.ExploredTerritories
            .Where(t => t.OwnerEmpireIndex == view.Meta.EmpireIndex)
            .OrderBy(t => t.TerritoryIndex)
            .FirstOrDefault();
        return own != null ? $"territoryId={own.TerritoryIndex}" : "territoryId=<OWN_TERRITORY_ID>";
    }

    internal static bool TryGetNonEmpty(Dictionary<string, string> args, string key, out string value)
    {
        value = string.Empty;
        if (args == null || !args.TryGetValue(key, out string? raw) || string.IsNullOrWhiteSpace(raw)) return false;
        value = raw.Trim();
        return value.Length > 0;
    }

    internal static bool TryGetCoordinateArguments(Dictionary<string, string> args) =>
        TryGetNonEmpty(args, "x", out _) || TryGetNonEmpty(args, "y", out _) ||
        TryGetNonEmpty(args, "column", out _) || TryGetNonEmpty(args, "row", out _);
}
