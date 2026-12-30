using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// Batch 3 (P1) translator for the two new high-value actions:
/// <list type="bullet">
/// <item><c>change_unit_spawn_position</c> (tool) =&gt; Bridge ActionType <c>change_unit_spawn_position</c>
/// (<c>OrderChangeUnitSpawnPosition{SettlementGUID, UnitSpawnType, WorldPosition}</c>), own-City + READY
/// spawn-pin candidate validation included so the model never reaches the engine with a known-illegal pin.</item>
/// <item><c>culture_transition</c> (tool) =&gt; Bridge ActionTypes <c>confirm_culture_change</c> /
/// <c>cancel_culture_change</c> (engine <c>OrderConfirmChangeFaction</c> / <c>OrderCancelChangeFaction</c>);
/// <c>advance_era(defer=true)</c> is mapped by <see cref="TryTranslateEconomyAndSocietyCommand"/> to the
/// non-confirming <c>adopt_culture</c> ActionType.</item>
/// </list>
/// Pure DTO translation: zero engine calls. All candidate/flags evidence is viewer-own data only.
/// </summary>
public sealed partial class SimulationOrderToolHandler
{
    private static (string? Error, GameActionCommandDto? Cmd)? TryTranslateSpawnAndCultureCommand(
        string callId,
        string lowerTool,
        Dictionary<string, string> args,
        EmpireCompleteHumanView view,
        Dictionary<string, string> p,
        int worldW)
    {
        bool TryResolveCoordTile(out int tileIndex, out string? coordErr) =>
            TryResolveCoordTileStatic(args, view, worldW, out tileIndex, out coordErr);

        string bridgeAction;
        switch (lowerTool)
        {
            case "change_unit_spawn_position":
            {
                string cityRaw = (args.GetValueOrDefault("cityId")
                                  ?? args.GetValueOrDefault("settlementGuid")
                                  ?? args.GetValueOrDefault("cityGuid")
                                  ?? string.Empty).Trim();
                if (cityRaw.Length == 0)
                {
                    return ("ERROR [MissingCityId]: `change_unit_spawn_position` requires `cityId` (the numeric settlementGuid " +
                            "of one of YOUR Cities from the cities panel / `[L2.4]`).", null);
                }
                if (!ulong.TryParse(cityRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong cityGuid) || cityGuid == 0UL)
                {
                    return ($"ERROR [InvalidCityId]: `cityId=\"{cityRaw}\"` must be a numeric own-City settlementGuid " +
                            "(e.g. `cityId=846`).", null);
                }

                var city = view.Settlements.FirstOrDefault(s => s.SettlementGuid == cityGuid);
                if (city == null)
                {
                    string ownCities = view.Settlements.Count > 0
                        ? string.Join(", ", view.Settlements.Take(12).Select(s => $"`{s.SettlementGuid}`({s.Status})"))
                        : "none";
                    return ($"ERROR [NotOwnCity]: `cityId={cityGuid}` is not one of your own settlements. Only own Cities can " +
                            $"re-point a spawn slot. Own settlements: {ownCities}.", null);
                }
                if (!string.Equals(city.Status, "City", StringComparison.OrdinalIgnoreCase))
                {
                    return ($"ERROR [CannotChangeSpawnOnOutpost]: City `{cityGuid}` has Status=`{city.Status}` — the engine only " +
                            "allows spawn re-pointing on `Status=City`; Outposts/Camps get their spawn point assigned automatically.", null);
                }

                string spawnTypeRaw = (args.GetValueOrDefault("spawnType")
                                       ?? args.GetValueOrDefault("unitSpawnType")
                                       ?? args.GetValueOrDefault("spawn")
                                       ?? string.Empty).Trim();
                if (spawnTypeRaw.Length == 0)
                {
                    return ("ERROR [MissingSpawnType]: `change_unit_spawn_position` requires `spawnType` " +
                            "(one of `Land|Maritime|Air|Missile`).", null);
                }
                if (!UnitSpawnTypeNames.IsValid(spawnTypeRaw))
                {
                    return ($"ERROR [InvalidSpawnType]: `spawnType=\"{spawnTypeRaw}\"` is invalid; pass one of " +
                            $"`{string.Join("|", UnitSpawnTypeNames.All)}`.", null);
                }
                string spawnType = UnitSpawnTypeNames.All.First(t => t.Equals(spawnTypeRaw, StringComparison.OrdinalIgnoreCase));

                if (!TryResolveCoordTile(out int targetTile, out string? coordErr))
                {
                    if (!string.IsNullOrEmpty(coordErr)) return (coordErr, null);
                    return ("ERROR [MissingCoordinates]: `change_unit_spawn_position` requires the target spawn hex — pass " +
                            "BOTH `x`+`y` (copied from the City's Unit Spawn Points READY list) or a non-negative `tileIndex`.", null);
                }

                var slots = city.UnitSpawnSlots ?? new List<UnitSpawnSlotDto>();
                bool hasSpawnFacts = slots.Count > 0;
                UnitSpawnSlotDto? slot = slots.FirstOrDefault(s =>
                    string.Equals(s.UnitSpawnType, spawnType, StringComparison.OrdinalIgnoreCase));
                var typeCandidates = (city.AvailableSpawns ?? new List<AvailableSpawnDto>())
                    .Where(sp => string.Equals(sp.UnitSpawnType, spawnType, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (!hasSpawnFacts && typeCandidates.Count == 0)
                {
                    return ($"ERROR [BridgeLacksSpawnFacts]: the current snapshot has no spawn-slot/candidate facts for City " +
                            $"`{cityGuid}` (older bridge or this pass did not extract them). Re-check `view_panel(tab=\"cities\")` " +
                            "and retry next round; no order was dispatched.", null);
                }

                bool typeKnown = (slot != null && slot.HasSpawnPoint) || typeCandidates.Count > 0;
                if (!typeKnown)
                {
                    string knownTypes = slots.Where(s => s.HasSpawnPoint).Select(s => s.UnitSpawnType).Where(t => !string.IsNullOrWhiteSpace(t)).ToList().Count > 0
                        ? string.Join(", ", slots.Where(s => s.HasSpawnPoint).Select(s => s.UnitSpawnType))
                        : "none";
                    return ($"ERROR [NoSpawnDistrictForType]: City `{cityGuid}` has no spawn-capable district for " +
                            $"`spawnType={spawnType}` (known spawn types: {knownTypes}). Build/claim the matching Harbor / " +
                            "Airport / missile-silo extension district first, or pick a different spawnType.", null);
                }

                var candidate = typeCandidates.FirstOrDefault(sp => sp.TileIndex == targetTile);
                if (candidate == null)
                {
                    string readyList = typeCandidates.Count > 0
                        ? string.Join("; ", typeCandidates.Take(8).Select(sp =>
                            $"{FormatSpawnCoord(sp)}({(sp.CanSelectNow ? "READY" : $"BLOCKED:{sp.FailureFlags}")}){(sp.IsSelected ? " CURRENT" : string.Empty)}"))
                        : "none";
                    return ($"ERROR [SpawnPointNotSelectable]: tile #{targetTile} is not a selectable `{spawnType}` spawn pin of " +
                            $"City `{cityGuid}`. Candidate `{spawnType}` pins: {readyList}. Pass the pin's `x`+`y` (or its tileIndex).", null);
                }

                if (candidate.IsSelected ||
                    (slot != null && slot.HasSpawnPoint && slot.TileIndex == targetTile) ||
                    (slot != null && slot.IsSelected && slot.TileIndex == targetTile))
                {
                    return ($"ERROR [SpawnPointAlreadySelected]: tile #{targetTile} is ALREADY the current `{spawnType}` spawn " +
                            $"point of City `{cityGuid}` — pick a different READY candidate pin.", null);
                }

                if (!candidate.CanSelectNow)
                {
                    string flags = string.IsNullOrWhiteSpace(candidate.FailureFlags) ? "Unknown" : candidate.FailureFlags;
                    return ($"ERROR [SpawnPointBlocked]: candidate `{spawnType}` pin {FormatSpawnCoord(candidate)} of City " +
                            $"`{cityGuid}` is not selectable now (FailureFlags=`{flags}`). {DescribeSpawnFailureFlags(candidate.FailureFlags)}",
                            null);
                }

                p["settlementGuid"] = cityGuid.ToString(CultureInfo.InvariantCulture);
                p["spawnType"] = spawnType;
                p["tileIndex"] = targetTile.ToString(CultureInfo.InvariantCulture);
                bridgeAction = "change_unit_spawn_position";
                break;
            }

            case "culture_transition":
            {
                string op = (args.GetValueOrDefault("op") ?? string.Empty).Trim().ToLowerInvariant();
                if (op != "confirm" && op != "cancel")
                {
                    return ($"ERROR [InvalidCultureOp]: `op=\"{op}\"` is invalid; pass `confirm` or `cancel` " +
                            "(the pending choice is created by `advance_era(..., defer=true)`).", null);
                }
                string target = (args.GetValueOrDefault("target")
                                 ?? args.GetValueOrDefault("culture")
                                 ?? string.Empty).Trim();
                if (target.Length==0 || args.ContainsKey("target") && args.ContainsKey("culture"))
                    return ("ERROR [PendingCultureRequired] Specify the exact pending culture ID once.",null);
                p["expectedCulture"] = target;
                bridgeAction = op == "confirm" ? "confirm_culture_change" : "cancel_culture_change";
                break;
            }

            default:
                return null;
        }

        return (null, new GameActionCommandDto
        {
            ActionId = callId,
            ActionType = bridgeAction,
            Parameters = p
        });
    }

    /// <summary>Formats "tileIndex(c,r)" for spawn candidates; -1 coordinates are omitted defensively.</summary>
    internal static string FormatSpawnCoord(AvailableSpawnDto spawn)
    {
        if (spawn == null) return "<unknown>";
        if (spawn.Column >= 0 && spawn.Row >= 0)
            return $"({spawn.Column},{spawn.Row})[tile#{spawn.TileIndex}]";
        return $"[tile#{spawn.TileIndex}]";
    }

    /// <summary>
    /// Maps the engine's spawn failure flags (decimal enum masks exposed as strings by the Bridge DTO) to a
    /// concrete next step. Only hints are produced; the authoritative decision is still the engine's flags.
    /// </summary>
    internal static string DescribeSpawnFailureFlags(string? failureFlags)
    {
        string flags = failureFlags ?? string.Empty;
        if (flags.Length == 0 || flags.Equals("None", StringComparison.OrdinalIgnoreCase))
            return "The engine reports the pin as selectable; if it was rejected anyway, re-check the live cities panel next round.";

        bool Has(string token, string? numericMask = null) =>
            flags.Contains(token, StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrEmpty(numericMask) && flags.Contains(numericMask, StringComparison.Ordinal));

        if (Has("SpawnLocationIsOccupied", "1024"))
            return "The spawn pin is occupied by a unit/army — move the blocking army off that tile (or pick another READY pin) and retry.";
        if (Has("ConstructionInsideBattle", "35184372088832"))
            return "Construction inside a battle area is blocked — resolve the battle/siege over that tile (`battle_command`/`siege_command`) first.";
        if (Has("SpawnLocationOutsideBesiegedMainBorough", "262144"))
            return "That spawn tile lies outside a besieged main borough — lift the siege / pick a pin inside the current borough area.";
        if (Has("SpawnLocationBlockedByConstruction", "288230376151711744"))
            return "That tile is blocked by construction — wait for the ongoing construction there to finish (or pick another READY pin).";
        if (Has("NoNavalSpawnPointAvailable", "549755813888"))
            return "No valid naval spawn point is available — build/claim a Harbor extension district on a valid water-adjacent tile first.";
        if (Has("SpawnLocationIsInvalid", "67108864") || Has("NotASpawnDistrict"))
            return "That tile is not a valid spawn district for this spawn type — pick a READY candidate pin of the same type.";
        if (Has("SettlementSpawnLocationIsFull"))
            return "The City spawn location is full (already occupied) — move the occupying army away or re-point to another READY pin.";
        return "Inspect the live cities panel (`view_panel(tab=\"cities\")`) for this City's current spawn slots/flags and pick a READY candidate.";
    }

    /// <summary>
    /// Shared dual-source pending-culture resolution: the Batch 1/2 GameSnapshot+AI fields remain authoritative
    /// (same judgement used by <c>MandatoryDecisionService</c>), the Batch 3 <see cref="NextFactionChoiceDto"/>
    /// supplies richer echo/CanConfirm/CanCancel evidence when the extractor has populated it.
    /// </summary>
    internal static (bool Chosen, bool Confirmed, string Name) ResolvePendingCulture(EraAndCultureState? era)
    {
        if (era == null) return (false, false, string.Empty);
        var nc = era.NextFactionChoice;
        bool chosen = era.HasReservation();
        bool confirmed = chosen && era.Confirmation()==true;
        string name = !string.IsNullOrWhiteSpace(nc?.NextFactionName)
            ? nc!.NextFactionName
            : (era.NextFactionName ?? string.Empty);
        return (chosen, confirmed, name);
    }
}
