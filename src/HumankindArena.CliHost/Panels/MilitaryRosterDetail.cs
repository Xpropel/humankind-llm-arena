using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static float? UnitMovementSpeed(ArmyCompleteState army,UnitCompleteState unit)=>
        army.IsOnWater || unit.IsEmbarked ? unit.NavalSpeed : unit.LandSpeed;

    public static string FormatUnitMovement(ArmyCompleteState army, UnitCompleteState unit)
    {
        var reading=UnitMovementSpeed(army,unit);
        if (reading is not float speed || speed<0 || V065RenderFacts.IsEngineSentinel(speed) ||
            !unit.HasMovementReading()) return "Unknown";
        float remaining = unit.MovementRatio!.Value * speed;
        return remaining > 0f && remaining < 0.05f
            ? $"<0.1/{speed:0.0}"
            : $"{remaining:0.0}/{speed:0.0}";
    }

    private static string FormatSignedProp(float value) =>
        value.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture);

    private static string FormatMultiplierProp(float value) =>
        value.ToString("0.###", CultureInfo.InvariantCulture) + "x";

    private static string FormatOwnArmyCombatMobilityLine(ArmyCompleteState army, OwnArmyConditionDto status)
    {
        var parts = new List<string>(8);
        if (status.SiegeWorksNetExact is decimal swExact && swExact != 0m)
            parts.Add($"SiegeWorksNet={swExact.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture)}/t");
        else if (status.SiegeWorksNet is float sw && float.IsFinite(sw) && sw != 0f)
            parts.Add($"SiegeWorksNet={FormatSignedProp(sw)}/t");
        if (status.LandSpeed is float ls && float.IsFinite(ls))
            parts.Add($"LandSpeed={ls.ToString("0.###", CultureInfo.InvariantCulture)}");
        if (status.NavalSpeed is float ns && float.IsFinite(ns))
            parts.Add($"NavalSpeed={ns.ToString("0.###", CultureInfo.InvariantCulture)}");
        if (!string.IsNullOrWhiteSpace(status.NavalTransportDefinitionName))
            parts.Add($"NavalTransport={OfficialEnglishLocalization.FormatDefinitionLabel(null, status.NavalTransportDefinitionName)}");
        if (status.RoadSpeedMultiplier is float road && float.IsFinite(road) && Math.Abs(road - 1f) > 0.0005f)
            parts.Add($"RoadSpeedMult={FormatMultiplierProp(road)}");
        if (status.RailSpeedMultiplier is float rail && float.IsFinite(rail) && Math.Abs(rail - 1f) > 0.0005f)
            parts.Add($"RailSpeedMult={FormatMultiplierProp(rail)}");
        if (status.OceanSpeedMultiplier is float ocean && float.IsFinite(ocean) && Math.Abs(ocean - 1f) > 0.0005f)
            parts.Add($"OceanSpeedMult={FormatMultiplierProp(ocean)}");
        if (status.RansackDurationReduction is float rdr && float.IsFinite(rdr) && rdr != 0f)
            parts.Add($"RansackDurationReduction={FormatSignedProp(rdr)}");
        if (status.RansackCombatStrengthBonus is float rsb && float.IsFinite(rsb) && rsb != 0f)
            parts.Add($"RansackStrBonus={FormatSignedProp(rsb)}");
        bool allCivilian = army.Units is { Count: > 0 } &&
            army.Units.All(u => u?.OwnAbilityTags != null && u.OwnAbilityTags.Contains("Civilian"));
        if (!army.HasDiplomat && !allCivilian && status.StealTradePower is float stp && float.IsFinite(stp) && stp != 0f)
            parts.Add($"StealTradePower={stp.ToString("0.###", CultureInfo.InvariantCulture)}");
        return parts.Count == 0 ? string.Empty : "- Combat/Mobility: " + string.Join(", ", parts);
    }

    private static string FormatOwnUnitCombatPropsLine(UnitCompleteState unit, OwnUnitConditionDto own)
    {
        var parts = new List<string>(8);
        if (own.SiegeWorksNetExact is decimal swExact && swExact != 0m)
            parts.Add($"SiegeWorksNet={swExact.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture)}/t");
        else if (own.SiegeWorksNet is float sw && float.IsFinite(sw) && sw != 0f)
            parts.Add($"SiegeWorksNet={FormatSignedProp(sw)}/t");
        bool bombardAllowed = unit.OwnAbilityTags == null || IsBombardCapable(unit);
        if (bombardAllowed)
        {
            if (own.BombardStrengthBonus is float bsb && float.IsFinite(bsb) && bsb != 0f)
                parts.Add($"BombardBonus={FormatSignedProp(bsb)}");
            if (own.BombardCenterStrengthBonus is float bcb && float.IsFinite(bcb) && bcb != 0f)
                parts.Add($"BombardCenterBonus={FormatSignedProp(bcb)}");
            if (own.BombardSplashStrengthBonus is float bsp && float.IsFinite(bsp) && bsp != 0f)
                parts.Add($"BombardSplashBonus={FormatSignedProp(bsp)}");
        }
        if (own.AmbushBonusCombatStrength is float amb && float.IsFinite(amb) && amb != 0f)
            parts.Add($"AmbushBonus={FormatSignedProp(amb)}");
        if (own.DistrictCombatStrengthBonus is float dcb && float.IsFinite(dcb) && dcb != 0f)
            parts.Add($"DistrictBonus={FormatSignedProp(dcb)}");
        if (own.RansackCombatStrengthBonus is float rcb && float.IsFinite(rcb) && rcb != 0f)
            parts.Add($"RansackBonus={FormatSignedProp(rcb)}");
        if (own.RoadSpeedMultiplier is float road && float.IsFinite(road) && Math.Abs(road - 1f) > 0.0005f)
            parts.Add($"RoadMult={FormatMultiplierProp(road)}");
        if (own.RailSpeedMultiplier is float rail && float.IsFinite(rail) && Math.Abs(rail - 1f) > 0.0005f)
            parts.Add($"RailMult={FormatMultiplierProp(rail)}");
        if (own.OceanSpeedMultiplier is float ocean && float.IsFinite(ocean) && Math.Abs(ocean - 1f) > 0.0005f)
            parts.Add($"OceanMult={FormatMultiplierProp(ocean)}");
        if (IsNoteworthyStealTradePower(unit, own.StealTradePower))
            parts.Add($"StealTradePower={own.StealTradePower!.Value.ToString("0.###", CultureInfo.InvariantCulture)}");
        if (!string.IsNullOrWhiteSpace(own.NavalTransportDefinitionName))
            parts.Add($"NavalTransport={OfficialEnglishLocalization.FormatDefinitionLabel(null, own.NavalTransportDefinitionName)}");
        return parts.Count == 0 ? string.Empty : "  - CombatProps: " + string.Join(", ", parts);
    }

    private const string PinnedThirdPartyBattleArenaLabel =
        "Locked (Pinned in third-party battle arena — not a participant)";

    private static bool HasObservedThirdPartyBattle(EmpireCompleteHumanView? view)
    {
        var battles = view?.Military?.ActiveBattles;
        if (view?.Meta == null || battles == null || battles.Count == 0)
            return false;
        bool compactSafe = view.Map?.HexTilesIncluded == false && PublicBattleMarker.CompactSafe(view);
        foreach (var b in battles)
        {
            if (b == null || b.IsFinished)
                continue;
            if (ObservedThirdPartyBattle(view, b))
                return true;
            if (compactSafe && b.BattleGuid == 0 && PublicBattleMarker.ActivePhase(b.BattleState))
                return true;
        }
        return false;
    }

    internal static bool IsPinnedInThirdPartyBattleArena(EmpireCompleteHumanView? view, ArmyCompleteState? army)
    {
        if (view?.Meta == null || army == null)
            return false;
        if (army.OwnerEmpireIndex != view.Meta.EmpireIndex)
            return false;
        if (army.IsLocked != true || army.OwnCondition?.IsLockedByBattle != true)
            return false;
        if (view.Meta.IsInBattle != false)
            return false;
        if (army.ViewerBattleSlot != null || !string.IsNullOrWhiteSpace(army.OwnCondition?.BattleRole))
            return false;
        return HasObservedThirdPartyBattle(view);
    }

    /// <summary>
    /// Collapses redundant <c>Locked=True, IsLockedByBattle=True</c> into clean <c>Locked (InBattle)</c>,
    /// distinguishing non-participant armies pinned inside an observed third-party battle arena while
    /// preserving native <c>False</c> / <c>Unknown</c> / non-battle lock distinctions.
    /// </summary>
    internal static string FormatArmyBattleRoleDisplay(EmpireCompleteHumanView? view, ArmyCompleteState army, string role)
    {
        string trimmed = role.Trim();
        if (!string.Equals(trimmed, "Reinforcement", StringComparison.OrdinalIgnoreCase))
            return trimmed;
        var linked = army.ViewerBattleSlot is int bSlot && bSlot >= 0
            ? view?.Military?.ActiveBattles?.FirstOrDefault(b => b != null && b.BattleGuid != 0 && !b.IsFinished && b.ViewerBattleSlot == bSlot)
              ?? view?.Military?.ActiveBattles?.FirstOrDefault(b => b != null && b.BattleGuid != 0 && b.ViewerBattleSlot == bSlot)
            : null;
        string coord = army.Column >= 0 && army.Row >= 0 ? $"({army.Column},{army.Row})" : "unknown";
        return linked != null
            ? $"Reinforcement (strategic map tile {coord}; deployed units appear on tactical hexes inside battleId={linked.BattleGuid})"
            : $"Reinforcement (strategic map tile {coord}; deployed units appear on tactical hexes inside the active battle)";
    }

    public static string FormatOwnArmyLockSummary(EmpireCompleteHumanView view, ArmyCompleteState army)
    {
        if (army == null) return "Locked=`Unknown`";
        bool? locked = army.IsLocked;
        bool? battleLocked = army.OwnerEmpireIndex == view?.Meta?.EmpireIndex
            ? army.OwnCondition?.IsLockedByBattle
            : null;
        if (locked == true && battleLocked == true)
            return IsPinnedInThirdPartyBattleArena(view, army)
                ? PinnedThirdPartyBattleArenaLabel
                : "Locked (InBattle)";
        string baseTag = $"Locked=`{locked?.ToString() ?? "Unknown"}`";
        if (view != null && army.OwnerEmpireIndex == view.Meta.EmpireIndex)
        {
            string battleExtra = OwnBattleLock(view, army);
            if (!string.IsNullOrEmpty(battleExtra))
                return baseTag + battleExtra;
        }
        return baseTag;
    }

    private static void AddDistinctReasonTokens(List<string> dest, HashSet<string> seen, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return;
        foreach (string part in raw.Split(new[] { '|', ',' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string tok = part.Trim();
            if (tok.Length == 0 || string.Equals(tok, "None", StringComparison.OrdinalIgnoreCase)) continue;
            if (seen.Add(tok)) dest.Add(tok);
        }
    }

    private static void AddMaskReasonTokens(List<string> dest, HashSet<string> seen, List<EngineFlags>? masks)
    {
        if (masks == null) return;
        foreach (var m in masks)
        {
            if (m?.Names == null) continue;
            foreach (string name in m.Names)
                AddDistinctReasonTokens(dest, seen, name);
        }
    }

    /// <summary>
    /// Enriches bare <c>Unavailable</c> unit care status with populated native failure flags or lock reasons
    /// (e.g. <c>LockedByBattle</c>, <c>InsufficientMoney</c>, <c>UpgradeBlockedReason</c>, engine masks).
    /// </summary>
    public static string FormatUnitCareStatusWithReason(ArmyCompleteState? army, UnitCompleteState unit, bool upgrade)
    {
        string raw = UnitCareStatus(unit, upgrade);
        bool isMissingResources = (upgrade ? unit.UpgradeResourcesMet : unit.HealResourcesMet) == false;
        if (!isMissingResources &&
            !string.Equals(raw, "Unavailable", StringComparison.Ordinal) &&
            !raw.StartsWith("Unavailable (", StringComparison.Ordinal))
            return raw.Contains('|') ? raw.Replace("|", ", ") : raw;

        var reasons = new List<string>(4);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (upgrade)
        {
            AddDistinctReasonTokens(reasons, seen, unit.UpgradeBlockedReason);
            AddDistinctReasonTokens(reasons, seen, unit.UpgradeFailureFlags);
            AddMaskReasonTokens(reasons, seen, unit.UpgradeMasks);
            if (army != null)
            {
                AddDistinctReasonTokens(reasons, seen, army.UpgradeFailureFlags);
                AddMaskReasonTokens(reasons, seen, army.UpgradeMasks);
            }
        }
        else
        {
            AddDistinctReasonTokens(reasons, seen, unit.HealFailureFlags);
            AddMaskReasonTokens(reasons, seen, unit.HealMasks);
            if (army != null)
            {
                AddDistinctReasonTokens(reasons, seen, army.HealFailureFlags);
                AddDistinctReasonTokens(reasons, seen, army.HealFailureReason);
                AddMaskReasonTokens(reasons, seen, army.HealMasks);
            }
        }

        if (army != null)
        {
            if (army.OwnCondition?.IsLockedByBattle == true &&
                !seen.Contains("ArmyLockedByBattle") && !seen.Contains("LockedByBattle"))
            {
                seen.Add("LockedByBattle");
                reasons.Add("LockedByBattle");
            }
            else if (army.IsLocked == true &&
                     !seen.Contains("ArmyLocked") && !seen.Contains("ArmyLockedByBattle") && !seen.Contains("LockedByBattle"))
            {
                seen.Add("ArmyLocked");
                reasons.Add("ArmyLocked");
            }

            if (upgrade && (army.UpgradeBudgetLimited == true || army.OwnCondition?.UpgradeQuote?.EnoughMoney == false) &&
                !reasons.Any(r => r.Contains("Money", StringComparison.OrdinalIgnoreCase)))
            {
                seen.Add("InsufficientMoney");
                reasons.Add("InsufficientMoney");
            }
        }

        if (upgrade && (unit.HasUpgradeRightHere == false || army?.HasUpgradeRightHere == false) &&
            !reasons.Any(r => r.Contains("Position", StringComparison.OrdinalIgnoreCase) ||
                              r.Contains("Territory", StringComparison.OrdinalIgnoreCase) ||
                              r.Contains("UpgradeUnavailableAtPosition", StringComparison.OrdinalIgnoreCase)))
        {
            seen.Add("UpgradeUnavailableAtPosition");
            reasons.Add("UpgradeUnavailableAtPosition");
        }

        if (isMissingResources)
        {
            return reasons.Count == 0
                ? "Missing required resources (strategic resource prereq)"
                : $"Blocked: Missing required resources (strategic resource prereq); {string.Join(", ", reasons)}";
        }
        return reasons.Count == 0 ? (raw.Contains('|') ? raw.Replace("|", ", ") : raw) : $"Unavailable ({string.Join(", ", reasons)})";
    }

    internal static string FormatOwnArmyIdleCareStatus(ArmyCompleteState? army, EmpireCompleteHumanView? view)
    {
        if (army == null || view?.Meta == null || army.OwnerEmpireIndex != view.Meta.EmpireIndex ||
            army.Units == null || army.Units.Count == 0)
            return string.Empty;
        if (army.Units.Any(u => u != null && (u.HealthRatio is > 0 and < 1 || u.HasUpgrade == true)))
            return string.Empty;
        bool allFullHp = army.Units.All(u => u != null && u.HealthRatio is >= 1f);
        bool noUpgrade = army.Units.All(u => u != null && u.HasUpgrade == false) ||
            (!army.Units.Any(u => u?.HasUpgrade == true) &&
             string.Equals(army.UpgradeFailureFlags?.Trim(), "NoUpgradeAvailable", StringComparison.OrdinalIgnoreCase));
        if (!allFullHp && !noUpgrade)
            return string.Empty;
        var parts = new List<string>(3);
        if (allFullHp) parts.Add("FullHP");
        if (noUpgrade) parts.Add("NoUpgradeAvailable");
        if (army.OwnCondition?.IsLockedByBattle == true) parts.Add("LockedByBattle");
        return "Care: " + string.Join(", ", parts);
    }

    internal static string FormatOwnArmyCareRowsWithReason(ArmyCompleteState army, EmpireCompleteHumanView view, bool upgrade)
    {
        if (army.OwnerEmpireIndex != view.Meta.EmpireIndex || army.Units == null) return string.Empty;
        var rows = new List<string>();
        int checkedUnits=0, ready=0;
        bool complete=true;
        UnitCompleteState? singleUnit = null;
        foreach (var unit in army.Units)
        {
            if (unit?.UnitGuid is not ulong id || id == 0 ||
                !ViewerUnitFacts.TryLocate(view, id, out var owner, out _) || owner != army)
            {
                complete=false;
                continue;
            }
            if (upgrade ? !unit.HasUpgrade.HasValue : unit.HealthRatio is null or <=0)complete=false;
            if (upgrade ? unit.HasUpgrade != true : unit.HealthRatio is not (> 0 and < 1)) continue;
            bool? can=upgrade ? unit.CanUpgradeNow : unit.CanHealNow;
            if (can.HasValue)
            {
                checkedUnits++;
                if (can.Value && (upgrade?unit.UpgradeResourcesMet:unit.HealResourcesMet)!=false)ready++;
            }
            string target = !upgrade ? string.Empty : string.IsNullOrWhiteSpace(unit.UpgradeDefinitionName)
                ? " → Unknown" : " → " + unit.UpgradeDefinitionName;
            rows.Add($"{id}{target} {FormatUnitCareStatusWithReason(army, unit, upgrade)} (Cost={UnitCarePrice(unit, upgrade)} Money)");
            singleUnit = rows.Count == 1 ? unit : null;
        }
        if (rows.Count == 0) return string.Empty;
        string label = upgrade ? "Upgrade" : "InstantHeal";
        string unitKind = upgrade ? "upgradeable" : "damaged";
        string summary = checkedUnits > 0
            ? (complete && checkedUnits == rows.Count
                ? $" · {ready}/{checkedUnits} {unitKind} ready"
                : $" · {ready}/{checkedUnits} ready among your checked units only")
            : "";
        string? quote=upgrade ? army.UpgradeTotalCost is >=0 && float.IsFinite(army.UpgradeTotalCost.Value)
            ? ViewerUnitFacts.Measure(null,army.UpgradeTotalCost) : null :
            army.HealCostKnown==true && army.HealCostExact>=0 ? ViewerUnitFacts.Measure(army.HealCostExact,army.HealCost) : null;
        string current=VerifiedCareQuote(army,view,upgrade);
        if (complete && current.Length>0)
        {
            string deduped = DeduplicateSingleUnitCareQuote(current, singleUnit, army, upgrade);
            if (deduped.Length > 0) summary += " · " + deduped;
        }
        else if (complete && quote!=null && (upgrade?army.OwnCondition?.UpgradeQuote:army.OwnCondition?.HealQuote)==null)
            summary+=$" · Game quote for all listed units={quote} Money";
        return $", {label}=`Per unit · {string.Join(" / ", rows)}{summary}`";
    }

    private static string DeduplicateSingleUnitCareQuote(string quote, UnitCompleteState? singleUnit, ArmyCompleteState army, bool upgrade)
    {
        if (singleUnit == null || string.IsNullOrWhiteSpace(quote)) return quote;
        var q = upgrade ? army.OwnCondition?.UpgradeQuote : army.OwnCondition?.HealQuote;
        if (q?.MoneyExact is not decimal quoteMoney) return quote;
        decimal? unitCost = TryReadUnitCareCost(singleUnit, upgrade);
        if (!unitCost.HasValue || unitCost.Value != quoteMoney) return quote;
        string amount = quoteMoney.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string moneyPrefix = $"Money quote={amount} (";
        if (quote.StartsWith(moneyPrefix, StringComparison.Ordinal) && quote.EndsWith(")", StringComparison.Ordinal))
            return quote.Substring(moneyPrefix.Length, quote.Length - moneyPrefix.Length - 1);
        string gamePrefix = $"Game quote for all listed candidates={amount} Money";
        if (quote.StartsWith(gamePrefix, StringComparison.Ordinal))
        {
            string tail = quote.Substring(gamePrefix.Length).Trim();
            if (tail.StartsWith("·", StringComparison.Ordinal))
                tail = tail.Substring(1).Trim();
            return tail;
        }
        return quote;
    }

    private static string FormatCareDetailsWithReason(ArmyCompleteState army, UnitCompleteState unit, bool upgrade)
    {
        bool? resources = upgrade ? unit.UpgradeResourcesMet : unit.HealResourcesMet;
        string label = upgrade ? "Upgrade" : "Heal";
        string tags = $", {label}Cost={UnitCarePrice(unit, upgrade)} Money, {label}Selection={FormatUnitCareStatusWithReason(army, unit, upgrade)}" +
            $", {label}ResourcesMet(Strategic)={resources?.ToString() ?? "Unknown"}";
        if (upgrade)
            tags += $", UpgradeRightHere={unit.HasUpgradeRightHere?.ToString() ?? "Unknown"}";
        var masks = upgrade ? unit.UpgradeMasks : unit.HealMasks;
        if (masks?.Count > 0)
            tags += $", {label}Masks=" + FormatCareMasks(masks);
        return tags;
    }

    /// <summary>
    /// FoW-safe explored territory name lookup: returns a clean display name only when
    /// <paramref name="territory"/> is non-null (from viewer <c>ExploredTerritories</c>) and carries
    /// a non-empty, non-placeholder native name. Never fabricates names for unexplored/unnamed territories.
    /// </summary>
    internal static string? TryGetCleanExploredTerritoryName(TerritoryCompleteState? territory)
    {
        if (territory == null || territory.TerritoryIndex < 0)
            return null;
        string? raw = territory.Name?.Trim();
        if (string.IsNullOrEmpty(raw))
            return null;
        if (raw.StartsWith("Territory_", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("Terr#", StringComparison.OrdinalIgnoreCase) ||
            raw.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ||
            raw.Equals($"Territory {territory.TerritoryIndex}", StringComparison.OrdinalIgnoreCase))
            return null;
        string clean = MapIdentity.Name(raw, string.Empty);
        if (string.IsNullOrWhiteSpace(clean) ||
            clean.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
            return null;
        return clean;
    }

    /// <summary>
    /// Formats <c>Terr#&lt;id&gt;</c> with the known explored territory name appended as
    /// <c>Terr#&lt;id&gt; (&lt;name&gt;)</c> when <paramref name="territory"/> is explored and cleanly named;
    /// otherwise stays bare <c>Terr#&lt;id&gt;</c> (100% FoW-safe).
    /// </summary>
    public static string FormatExploredTerritoryTag(TerritoryCompleteState? territory, int territoryIndex)
    {
        if (territoryIndex < 0)
            return $"Terr#{territoryIndex}";
        string? name = territory != null && territory.TerritoryIndex == territoryIndex
            ? TryGetCleanExploredTerritoryName(territory)
            : null;
        return name != null ? $"Terr#{territoryIndex} ({name})" : $"Terr#{territoryIndex}";
    }

    /// <summary>
    /// Viewer-scoped FoW-safe lookup over <c>view.Map.ExploredTerritories</c>: surfaces the known
    /// territory name alongside <c>Terr#&lt;id&gt;</c> only for explored, cleanly named territories.
    /// </summary>
    public static string FormatExploredTerritoryTag(EmpireCompleteHumanView? view, int territoryIndex)
    {
        if (territoryIndex < 0)
            return $"Terr#{territoryIndex}";
        var territories = view?.Map?.ExploredTerritories;
        if (territories == null || territories.Count == 0)
            return $"Terr#{territoryIndex}";
        TerritoryCompleteState? match = null;
        for (int i = 0; i < territories.Count; i++)
        {
            var t = territories[i];
            if (t != null && t.TerritoryIndex == territoryIndex)
            {
                match = t;
                break;
            }
        }
        return FormatExploredTerritoryTag(match, territoryIndex);
    }

    /// <summary>
    /// Formats a single Active Ransack bullet for the military overview without emitting
    /// raw <c>E-1</c> / <c>E{minor}</c> owner tags or empty backtick pairs (<c>``</c>).
    /// </summary>
    internal static string FormatActiveRansackLine(EmpireCompleteHumanView view, ActiveRansackDto rk)
    {
        if (rk == null)
            return string.Empty;
        string armyActor = V065FollowupRenderFacts.FormatBattleReportActorLabel(view, rk.ArmyEmpireIndex);
        string targetOwner = rk.TargetEmpireIndex >= 0
            ? V065FollowupRenderFacts.FormatBattleReportActorLabel(view, rk.TargetEmpireIndex)
            : ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) ? "owner unknown" : "Unclaimed/Neutral";
        string dist = !string.IsNullOrWhiteSpace(rk.DistrictDefinitionName)
            ? OfficialEnglishLocalization.FormatDefinitionLabel(null, rk.DistrictDefinitionName)
            : string.Empty;
        string targetType = !string.IsNullOrWhiteSpace(rk.TargetType)
            ? rk.TargetType.Trim()
            : string.Empty;
        string targetDesc;
        if (dist.Length > 0 && targetType.Length > 0)
            targetDesc = $"{targetOwner} {dist} ({targetType})";
        else if (dist.Length > 0)
            targetDesc = $"{targetOwner} {dist}";
        else if (targetType.Length > 0)
            targetDesc = $"{targetOwner} {targetType}";
        else
            targetDesc = targetOwner;
        string ransackTurns = rk.RemainingTurns == int.MaxValue
            ? "`permanent`"
            : rk.RemainingTurns < 0
                ? "turns left `unknown`"
                : $"`{EnginePanelInspector.FormatTurnTimer(rk.RemainingTurns, rk.InitialDuration)}` turns left";
        return $"- Army `{rk.ArmyGuid}` ({armyActor}) ransacking {targetDesc} @ ({rk.Column},{rk.Row}) — {ransackTurns}{FormatRansackInlineDetails(rk)}";
    }

    private static float? KnownBattleRatio(float? ratio) =>
        ratio is float v && float.IsFinite(v) && v >= 0f ? v : null;

    private static bool ViewerParticipatesInBattle(BattleCompleteState b, int viewer) =>
        b.ViewerTurn?.EmpireIndex == viewer ||
        b.AttackerEmpireIndex == viewer ||
        b.DefenderEmpireIndex == viewer;
    /// <summary>
    /// Unified viewer-owned read-only inspection card for a tactical battle-unit GUID (<c>[bu=&lt;id&gt;]</c>)
    /// found in <see cref="BattleCompleteState.BattleUnits"/> or <see cref="BattleReportDto.Units"/>.
    /// Returns <c>null</c> fail-closed for non-participant, foreign, ambiguous, or unknown IDs.
    /// </summary>
    public static string? TryRenderOwnBattleUnitInspection(EmpireCompleteHumanView? view, ulong unitId)
    {
        if (view?.Meta == null || view.Meta.EmpireIndex < 0 || unitId == 0UL || view.Military?.ActiveBattles == null)
            return null;
        int viewer = view.Meta.EmpireIndex;
        BattleCompleteState? matchedBattle = null;
        BattleUnitDto? matchedBu = null;
        BattleReportUnitDto? matchedRu = null;
        foreach (var candidate in view.Military.ActiveBattles)
        {
            if (candidate == null || candidate.BattleGuid == 0UL || !ViewerParticipatesInBattle(candidate, viewer))
                continue;
            if (candidate.BattleUnits?.Any(u => u != null && u.OwnBattleUnitGuid == unitId && u.EmpireIndex != viewer) == true ||
                candidate.Report?.Units?.Any(u => u != null && u.BattleUnitGuid == unitId && u.EmpireIndex != viewer) == true)
                return null;
            var ownUnits=candidate.BattleUnits?.Where(u=>u?.OwnBattleUnitGuid==unitId && u.EmpireIndex==viewer).Take(2).ToArray();
            var reports=candidate.Report?.Units?.Where(u=>u?.BattleUnitGuid==unitId && u.EmpireIndex==viewer).Take(2).ToArray();
            if(ownUnits is {Length:>1} || reports is {Length:>1})return null;
            var candBu=ownUnits?.SingleOrDefault();
            var candRu=reports?.SingleOrDefault();
            if (candBu == null && candRu == null) continue;
            if (matchedBattle != null) return null;
            matchedBattle = candidate;
            matchedBu = candBu;
            matchedRu = candRu;
        }
        if (matchedBattle == null) return null;

        var b = matchedBattle;
        var bu = matchedBu;
        var ru = matchedRu;
        string battleType = string.IsNullOrWhiteSpace(b.BattleType) ? "Battle" : b.BattleType.Trim();
        string battleState = string.IsNullOrWhiteSpace(b.BattleState) ? "Unknown" : b.BattleState.Trim();
        string roundPart = b.CurrentRound.HasValue || b.MaximumRoundCount > 0
            ? $", Round={(b.CurrentRound?.ToString(CultureInfo.InvariantCulture) ?? "?")}/{(b.MaximumRoundCount is int maxR && maxR > 0 ? maxR.ToString(CultureInfo.InvariantCulture) : "?")}"
            : string.Empty;
        var sb = new StringBuilder(512);
        sb.AppendLine($"## Tactical Battle Unit [bu={unitId}] (Read-Only) | battleId={b.BattleGuid} ({battleType}, State={battleState}{roundPart})");
        bool paused = BattleTurnPause.Current(view,b);
        sb.AppendLine(paused ? $"- Tactical ID [bu={unitId}] in battle:{b.BattleGuid}. {BattleTurnPause.Notice}" :
            $"- Note: `[bu={unitId}]` is a tactical battle-unit ID inside `battle:{b.BattleGuid}`, not a strategic roster `unit:<id>`. For full tactical state and commands, call `view_panel(tab=\"military\", targetId=\"battle:{b.BattleGuid}\")`.");

        string defName = !string.IsNullOrWhiteSpace(ru?.DefinitionName) ? ru!.DefinitionName : (bu?.DefinitionName ?? string.Empty);
        string locName = !string.IsNullOrWhiteSpace(ru?.LocalizedName) ? ru!.LocalizedName : (bu?.LocalizedName ?? string.Empty);
        string unitLabel = !string.IsNullOrWhiteSpace(defName) || !string.IsNullOrWhiteSpace(locName)
            ? OfficialEnglishLocalization.FormatDefinitionLabel(locName, defName)
            : "Unknown Unit";
        string unitState = !string.IsNullOrWhiteSpace(bu?.State) ? bu!.State.Trim()
            : (!string.IsNullOrWhiteSpace(ru?.BattleUnitState) ? ru!.BattleUnitState.Trim() : "Unknown");
        int? col = bu != null && bu.Column >= 0 && bu.Row >= 0 ? (int?)bu.Column : (ru != null && ru.Column >= 0 && ru.Row >= 0 ? (int?)ru.Column : null);
        int? row = bu != null && bu.Column >= 0 && bu.Row >= 0 ? (int?)bu.Row : (ru != null && ru.Column >= 0 && ru.Row >= 0 ? (int?)ru.Row : null);
        string posTag = col is int c && row is int r ? $" @ ({c},{r})" : string.Empty;
        string classTag = !string.IsNullOrWhiteSpace(ru?.UnitClassName) ? $", Class={ru!.UnitClassName.Trim()}" : string.Empty;
        sb.AppendLine($"- Unit={unitLabel}{classTag} | State={unitState}{posTag}");

        var combatParts = new List<string>(6);
        float? hpRatio = KnownBattleRatio(ru?.HealthRatio) ?? KnownBattleRatio(bu?.CombatHealthRatio);
        combatParts.Add(hpRatio.HasValue ? $"HP={ViewerUnitFacts.Number(hpRatio.Value * 100f)}%" : "HP=Unknown");
        decimal? strExact = ru?.CombatStrengthExact ?? ru?.ViewerTurn?.BaseStrengthExact;
        float? strFloat = ru?.CombatStrength ?? ru?.ViewerTurn?.BaseStrength;
        if (strExact.HasValue || (strFloat.HasValue && float.IsFinite(strFloat.Value) && strFloat.Value >= 0f && !V065RenderFacts.IsEngineSentinel(strFloat.Value)))
            combatParts.Add($"Strength={ViewerUnitFacts.Measure(strExact, strFloat)}");
        float? dmg = KnownBattleRatio(bu?.AttackDamage) ?? KnownBattleRatio(ru?.AttackDamage);
        if (dmg.HasValue && !V065RenderFacts.IsEngineSentinel(dmg.Value))
            combatParts.Add($"Dmg={V065RenderFacts.FormatEngineNumber(dmg.Value, "0.###")}");
        float? kills = KnownBattleRatio(bu?.UnitsKilled) ?? KnownBattleRatio(ru?.UnitsKilled);
        if (kills.HasValue && !V065RenderFacts.IsEngineSentinel(kills.Value))
            combatParts.Add($"Kills={V065RenderFacts.FormatEngineNumber(kills.Value, "0.###")}");
        if (bu?.IsDead == true || ru?.IsDead == true)
            combatParts.Add("DEAD");
        else if (ru?.IsUndeployed == true)
            combatParts.Add("Undeployed");
        if (bu?.AntiAirCombatStrength is float aa && float.IsFinite(aa) && aa >= 0f && !V065RenderFacts.IsEngineSentinel(aa))
            combatParts.Add($"AntiAir={V065RenderFacts.FormatEngineNumber(aa, "0.###")}");
        sb.AppendLine("- Combat: " + string.Join(", ", combatParts));

        bool emittedVeterancy = false;
        var vt = ru?.ViewerTurn;
        if (vt != null)
        {
            var turnParts = new List<string>(9);
            if (vt.MovementRatio is float mr && float.IsFinite(mr) && mr >= 0f)
                turnParts.Add($"MP={ViewerUnitFacts.Number(mr * 100f)}%");
            if (vt.LandSpeed is int ls && ls >= 0)
                turnParts.Add($"LandSpeed={ls.ToString(CultureInfo.InvariantCulture)}");
            if (vt.NavalSpeed is int ns && ns >= 0)
                turnParts.Add($"NavalSpeed={ns.ToString(CultureInfo.InvariantCulture)}");
            if (vt.AttackRange is float ar && float.IsFinite(ar) && ar >= 0f)
                turnParts.Add($"AttackRange={V065RenderFacts.FormatEngineNumber(ar, "0.###")}");
            if (vt.VisionRange is float vr && float.IsFinite(vr) && vr >= 0f)
                turnParts.Add($"VisionRange={V065RenderFacts.FormatEngineNumber(vr, "0.###")}");
            if (vt.VeterancyLevel is float vet && float.IsFinite(vet) && vet >= 0f && !V065RenderFacts.IsEngineSentinel(vet))
            {
                turnParts.Add($"Veterancy={V065RenderFacts.FormatEngineNumber(vet, "0.###")}");
                emittedVeterancy = true;
            }
            if (vt.IsTurnFinished.HasValue)
                turnParts.Add($"TurnFinished={vt.IsTurnFinished.Value}");
            if (vt.IsDeployedAndIdle.HasValue)
                turnParts.Add($"DeployedIdle={vt.IsDeployedAndIdle.Value}");
            if (vt.OwnRoundActions != null)
                turnParts.Add($"OwnRoundActions={FormatOwnRoundActionsText(vt.OwnRoundActions)}");
            if (turnParts.Count > 0)
                sb.AppendLine("- BattleTurn: " + string.Join(", ", turnParts));
        }

        var names=CurrentBattleActions(vt?.OwnRoundActions);
        string Flag(string flag)=>names==null?"Unknown":names.Contains(flag,StringComparer.Ordinal).ToString();
        var roundActionParts = new List<string>(4) {
            $"HasMoved=`{Flag("HasMoved")}`", $"HasAttacked=`{Flag("HasAttacked")}`" };
        if (ru?.CanMove.HasValue == true) roundActionParts.Add($"CanMove=`{ru.CanMove.Value}`");
        if (ru?.CanAttack.HasValue == true) roundActionParts.Add($"CanAttack=`{ru.CanAttack.Value}`");
        sb.AppendLine((paused ? "- RoundActions (no unit input): " : "- RoundActions: ") + string.Join(", ", roundActionParts));
        if (!string.IsNullOrWhiteSpace(bu?.OwnActionDoneInBattleFlags))
            sb.AppendLine($"- Battle history (cumulative)={bu.OwnActionDoneInBattleFlags.Trim()}."+(paused ? "" : " Use this round's actions, TurnFinished and current cursor for availability."));

        var refParts = new List<string>(2);
        bool inOwnArmies = ru != null && ru.ArmyGuid > 0UL &&
            view.Military?.OwnArmies?.Any(a => a != null && a.OwnerEmpireIndex == viewer && a.ArmyGuid == ru.ArmyGuid) == true;
        if (ru != null && ru.ArmyGuid > 0UL)
        {
            refParts.Add(inOwnArmies
                ? $"armyId={ru.ArmyGuid}"
                : $"armyId={ru.ArmyGuid} (city militia/garrison virtual battle army — not in strategic OwnArmies)");
        }
        else if (ru != null && ru.ArmyGuid == 0UL)
        {
            refParts.Add("Militia / city garrison virtual battle army (not in strategic OwnArmies)");
        }
        if (ru != null && ru.UnitGuid > 0UL) refParts.Add($"strategic unitId={ru.UnitGuid}");
        if (refParts.Count > 0)
            sb.AppendLine("- Linked strategic roster: " + string.Join(", ", refParts));
        if (ru != null && ru.UnitGuid > 0UL && ViewerUnitFacts.TryLocate(view, ru.UnitGuid, out _, out var stratUnit) && stratUnit != null)
        {
            var progParts = new List<string>(3);
            if (!emittedVeterancy && stratUnit.VeterancyLevel is float sVet && float.IsFinite(sVet) && sVet >= 0f && !V065RenderFacts.IsEngineSentinel(sVet))
                progParts.Add($"Veterancy={V065RenderFacts.FormatEngineNumber(sVet, "0.###")}");
            if (stratUnit.Experience is float xp && float.IsFinite(xp) && xp >= 0f && !V065RenderFacts.IsEngineSentinel(xp))
                progParts.Add($"XP={V065RenderFacts.FormatEngineNumber(xp, "0.###")}");
            if (stratUnit.OwnCondition is { } ownCond)
            {
                if (ownCond.IsMaxVeterancyLevel == true)
                    progParts.Add("XPToNextLevel=MaxLevel");
                else if (ownCond.ExperienceToNextLevelExact is decimal xpNext && xpNext >= 0m)
                {
                    string thrPart = ownCond.ExperienceThresholdExact is decimal xpThr && xpThr >= 0m
                        ? $" (next threshold {xpThr.ToString("0.###", CultureInfo.InvariantCulture)})"
                        : string.Empty;
                    progParts.Add($"XPToNextLevel={xpNext.ToString("0.###", CultureInfo.InvariantCulture)}{thrPart}");
                }
            }
            if (progParts.Count > 0)
                sb.AppendLine("- Strategic progression: " + string.Join(", ", progParts));
        }
        if (ru != null && ru.UnitGuid > 0UL)
            sb.AppendLine($"- Live preview pointer: use strategic unit:{ru.UnitGuid} (or live bridge veterancy:{ru.UnitGuid} / unit_props:{ru.UnitGuid}); tactical [bu={unitId}] is not accepted by live veterancy/unit_props.");
        else
            sb.AppendLine($"- Live preview pointer: tactical [bu={unitId}] is not accepted by live veterancy/unit_props (no linked strategic OwnArmies unitId).");
        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Viewer-owned read-only inspection card for a virtual city militia/garrison battle army GUID
    /// (not in strategic <see cref="MilitaryCompleteState.OwnArmies"/>). Strictly fail-closed for
    /// foreign, non-participant, strategic-roster, ambiguous, or unknown IDs.
    /// </summary>
    public static string? TryRenderOwnVirtualBattleArmyInspection(EmpireCompleteHumanView? view, ulong armyId)
    {
        if (view?.Meta == null || view.Meta.EmpireIndex < 0 || armyId == 0UL || view.Military?.ActiveBattles == null)
            return null;
        int viewer = view.Meta.EmpireIndex;
        if (view.Military.OwnArmies?.Any(a => a != null && a.ArmyGuid == armyId) == true)
            return null;

        BattleCompleteState? matchedBattle = null;
        List<BattleReportUnitDto>? matchedUnits = null;
        foreach (var b in view.Military.ActiveBattles)
        {
            if (b == null || b.BattleGuid == 0UL || b.Report?.Units == null) continue;
            if (b.Report.Units.Any(u => u != null && u.ArmyGuid == armyId && u.EmpireIndex != viewer))
                return null;
            if (!ViewerParticipatesInBattle(b, viewer)) continue;
            var ownUnits = b.Report.Units.Where(u => u != null && u.ArmyGuid == armyId && u.EmpireIndex == viewer).ToList();
            if (ownUnits.Count == 0) continue;
            if (matchedBattle != null && matchedBattle.BattleGuid != b.BattleGuid)
                return null;
            matchedBattle = b;
            matchedUnits = ownUnits;
        }
        if (matchedBattle == null || matchedUnits == null || matchedUnits.Count == 0)
            return null;

        string battleType = string.IsNullOrWhiteSpace(matchedBattle.BattleType) ? "Battle" : matchedBattle.BattleType.Trim();
        string battleState = string.IsNullOrWhiteSpace(matchedBattle.BattleState) ? "Unknown" : matchedBattle.BattleState.Trim();
        string curRnd = matchedBattle.CurrentRound?.ToString(CultureInfo.InvariantCulture) ?? "?";
        string maxRnd = matchedBattle.MaximumRoundCount is int mRnd && mRnd > 0 ? mRnd.ToString(CultureInfo.InvariantCulture) : "?";
        var sb = new StringBuilder(512);
        sb.AppendLine($"## Virtual Garrison / Militia Battle Army #{armyId} (Read-Only) | battleId={matchedBattle.BattleGuid} ({battleType}, State={battleState}, Round {curRnd}/{maxRnd})");
        sb.AppendLine(BattleTurnPause.Current(view,matchedBattle) ? $"- Virtual militia/garrison army {armyId}. No strategic orders. {BattleTurnPause.Notice}" :
            $"- Scope: `armyId={armyId}` is a virtual city militia/garrison battle army inside `battle:{matchedBattle.BattleGuid}`, not a strategic `OwnArmies` entity — cannot receive strategic orders (`move_army`/`army_transfer`); command member units tactically via `battle_command` using `[bu=<id>]`.");

        var sieges = view.Military.ActiveSieges?.Where(s => s != null && s.BattleGuid == matchedBattle.BattleGuid &&
            BridgeViewerSafetyRules.CanExposeSiegeFullFields(s.ViewerRole) &&
            ((s.ViewerRole == BattleActionPolicy.ViewerRoleDefender && s.DefenderEmpireIndex == viewer) ||
             (s.ViewerRole == BattleActionPolicy.ViewerRoleBesieger && s.BesiegerEmpireIndex == viewer))).Take(2).ToList();
        if (sieges?.Count == 1)
        {
            var s = sieges[0];
            var siegeParts = new List<string>(3)
            {
                s.SettlementGuid != 0UL ? $"City=`{MapIdentity.Name(s.SettlementName)}` (cityId={s.SettlementGuid})" : "City=unknown"
            };
            string militiaTag = V065RenderFacts.FormatSiegeMilitiaTag(s);
            if (militiaTag.Length > 0) siegeParts.Add(militiaTag);
            string fatigueTag = V065RenderFacts.FormatSiegeFatigueTag(s);
            if (fatigueTag.Length > 0) siegeParts.Add(fatigueTag);
            sb.AppendLine("- Linked Siege: " + string.Join(" | ", siegeParts));
        }

        sb.AppendLine($"### Member Battle Units ({matchedUnits.Count})");
        ulong firstBuId = 0UL;
        foreach (var u in matchedUnits)
        {
            if (firstBuId == 0UL && u.BattleUnitGuid > 0UL) firstBuId = u.BattleUnitGuid;
            var bu = u.BattleUnitGuid > 0UL
                ? matchedBattle.BattleUnits?.FirstOrDefault(x => x != null && x.OwnBattleUnitGuid == u.BattleUnitGuid && x.EmpireIndex == viewer)
                : null;
            string unitLabel = !string.IsNullOrWhiteSpace(u.DefinitionName) || !string.IsNullOrWhiteSpace(u.LocalizedName)
                ? OfficialEnglishLocalization.FormatDefinitionLabel(u.LocalizedName, u.DefinitionName)
                : "Unknown Unit";
            string idTag = u.BattleUnitGuid > 0UL ? $"[bu={u.BattleUnitGuid}]" : "[bu=unknown]";
            string classTag = !string.IsNullOrWhiteSpace(u.UnitClassName) ? $", Class={u.UnitClassName.Trim()}" : string.Empty;
            int? col = u.Column >= 0 && u.Row >= 0 ? (int?)u.Column : (bu != null && bu.Column >= 0 && bu.Row >= 0 ? (int?)bu.Column : null);
            int? row = u.Column >= 0 && u.Row >= 0 ? (int?)u.Row : (bu != null && bu.Column >= 0 && bu.Row >= 0 ? (int?)bu.Row : null);
            string posTag = col is int c && row is int r ? (u.IsUndeployed ? $" entry ({c},{r})" : $" @ ({c},{r})") : (u.IsUndeployed ? " Undeployed" : string.Empty);
            float? hpRatio = KnownBattleRatio(u.HealthRatio) ?? KnownBattleRatio(bu?.CombatHealthRatio);
            var parts = new List<string>(8) { hpRatio.HasValue ? $"HP={ViewerUnitFacts.Number(hpRatio.Value * 100f)}%" : "HP=Unknown" };
            decimal? strExact = u.CombatStrengthExact ?? u.ViewerTurn?.BaseStrengthExact;
            float? strFloat = u.CombatStrength ?? u.ViewerTurn?.BaseStrength;
            if (strExact.HasValue || (strFloat.HasValue && float.IsFinite(strFloat.Value) && strFloat.Value >= 0f && !V065RenderFacts.IsEngineSentinel(strFloat.Value)))
                parts.Add($"Strength={ViewerUnitFacts.Measure(strExact, strFloat)}");
            if (u.ViewerTurn is { } uvt)
            {
                if (uvt.LandSpeed is int ls && ls >= 0) parts.Add($"LandSpeed={ls.ToString(CultureInfo.InvariantCulture)}");
                if (uvt.NavalSpeed is int ns && ns >= 0) parts.Add($"NavalSpeed={ns.ToString(CultureInfo.InvariantCulture)}");
                if (uvt.VeterancyLevel is float vet && float.IsFinite(vet) && vet >= 0f && !V065RenderFacts.IsEngineSentinel(vet))
                    parts.Add($"Veterancy={V065RenderFacts.FormatEngineNumber(vet, "0.###")}");
                if (uvt.OwnRoundActions != null) parts.Add($"OwnRoundActions={FormatOwnRoundActionsText(uvt.OwnRoundActions)}");
                if (uvt.IsTurnFinished.HasValue) parts.Add($"TurnFinished={uvt.IsTurnFinished.Value}");
            }
            if (u.IsDead) parts.Add("DEAD");
            sb.AppendLine($"- `{idTag}` {unitLabel}{classTag}{posTag} | {string.Join(", ", parts)}");
        }
        string unitNav = firstBuId > 0UL ? $"`unit:{firstBuId}` (or `unit:<buId>`)" : "`unit:<buId>`";
        sb.AppendLine($"- Navigation: `view_panel(tab=\"military\", targetId=\"battle:{matchedBattle.BattleGuid}\")`, `targetId=\"battle:{matchedBattle.BattleGuid}:roster\"`, or {unitNav}.");
        return sb.ToString().TrimEnd();
    }

    private static string RenderOwnUnitDetail(EmpireCompleteHumanView view, string token)
    {
        if (!ulong.TryParse(token, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var id))
            return "No matching own unit. Copy a unitId from your military roster.";
        if (!ViewerUnitFacts.TryLocate(view, id, out var army, out var unit))
            return TryRenderOwnBattleUnitInspection(view, id)
                ?? "No matching own unit. Copy a unitId from your military roster.";
        var text = new StringBuilder();
        string terrSuffix = army.TerritoryIndex >= 0 ? $" {FormatExploredTerritoryTag(view, army.TerritoryIndex)}" : string.Empty;
        text.AppendLine($"## Own armyId={army.ArmyGuid} @ ({army.Column},{army.Row}){terrSuffix} | unitId={id}");
        text.AppendLine($"- Unit type={unit.DefinitionName}{EntityNameDisplay.UnitCustomTag(unit)} | HP={ViewerUnitFacts.Number(unit.HealthRatio * 100f)}%, " +
            $"Strength={ViewerUnitFacts.Measure(unit.CombatStrengthExact,unit.CombatStrength)}, MP={FormatUnitMovement(army, unit)}");
        AppendOwnArmyDetail(text, army, view, unit);
        return text.ToString().TrimEnd();
    }

    // Only reached after matching both GUID and owner against this viewer's own roster.
    // Unit speed and remaining movement ratio are separate engine fields. A stack can mix speeds.
    private static void AppendOwnArmyDetail(StringBuilder sb, ArmyCompleteState army, EmpireCompleteHumanView view,
        UnitCompleteState? selected = null)
    {
        static string N(float? number) =>
            number is >=0 ? V065RenderFacts.FormatEngineNumber(number.Value, "0.###") : "Unknown";

        sb.AppendLine($"- State={army.State}, Retreating={army.IsRetreating}, Trespassing={army.IsTrespassing}, " +
            $"HasDiplomat={army.HasDiplomat}, IntelGatherer={army.IsIntelGatherer?.ToString() ?? "Unknown"}, Detection={N(army.StealthDetection)}");
        if (army.StealthMax > 0 && !V065RenderFacts.IsEngineSentinel(army.StealthMax))
            sb.AppendLine($"- Stealth={N(army.StealthValue)}/{N(army.StealthMax)}");
        if (army.OwnerEmpireIndex == view.Meta.EmpireIndex && army.OwnCondition is { } status)
        {
            sb.AppendLine($"- InHealingArea={status.InHealingArea} (position only), CanTrespass={status.CanTrespass}, " +
                $"TrespassingDemilitarized={status.TrespassingDemilitarized}, Outlaw={status.IsOutlaw}");
            static string Reading(float? number) => number.HasValue
                ? V065RenderFacts.FormatEngineNumber(number.Value, "0.###") : "Unknown";
            static string Turns(int? n) => n is >= 0 and < int.MaxValue ? n.Value.ToString() : "Unknown";
            if (army.State=="CuttingForest" && status.CutForest is {} cut)
            {
                static string Amount(decimal? v)=>v?.ToString("G29",System.Globalization.CultureInfo.InvariantCulture)??"Unknown";
                sb.AppendLine($"- Cutting forest | Progress={Amount(cut.Stock)}/{Amount(cut.GaugeSize)}, RemainingTurns={Turns(cut.RemainingTurns)}, " +
                    $"ProductionGain={Amount(cut.ProductionGain)}, SiegePointNet={Amount(cut.SiegePointNet)}, PollutionGain={Amount(cut.PollutionGain)}");
            }
            string lockLead = army.IsLocked == true && status.IsLockedByBattle == true
                ? $"Lock={(IsPinnedInThirdPartyBattleArena(view, army) ? PinnedThirdPartyBattleArenaLabel : "Locked (InBattle)")}"
                : $"BattleLock={status.IsLockedByBattle?.ToString() ?? "Unknown"}";
            sb.AppendLine($"- {lockLead}, HealthRegen={Reading(status.HealthRegen)}, " +
                $"AttritionDamageRatio={Reading(status.AttritionDamageRatio)}, TrespassingDamageRatio={Reading(status.TrespassingDamageRatio)}");
            string combatMobilityLine = FormatOwnArmyCombatMobilityLine(army, status);
            if (combatMobilityLine.Length > 0)
                sb.AppendLine(combatMobilityLine);
            if (army.StealthMax > 0 && !V065RenderFacts.IsEngineSentinel(army.StealthMax))
                sb.AppendLine($"- StealthRegen={Reading(status.StealthRegen)}, TurnsToReplenish={Turns(status.TurnsToReplenishStealth)}, " +
                    $"TurnsToDeplete={Turns(status.TurnsToDepleteStealth)}, RegenFlags={(string.IsNullOrEmpty(status.StealthRegenFailures) ? "Unknown" : status.StealthRegenFailures)}");
            if (army.ViewerBattleSlot >= 0 && !string.IsNullOrEmpty(status.BattleRole))
                sb.AppendLine($"- BattleRole={FormatArmyBattleRoleDisplay(view, army, status.BattleRole)}");
        }
        if (selected == null && ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 17))
        {
            string idleCare = FormatOwnArmyIdleCareStatus(army, view);
            if (idleCare.Length > 0)
                sb.AppendLine($"- {idleCare}");
        }
        if (army.AvailableUnitTags is { Count: > 0 })
        {
            string ctlNote = army.AvailableUnitTags.Any(t =>
                t != null && t.StartsWith("CannotTargetLand:", StringComparison.OrdinalIgnoreCase))
                ? " (note: raw native UnitTagAsAbilityAvailability; the engine natively sets CannotTargetLand on ordinary land units too — it does NOT prevent fighting land armies; verify via battle_preview or army_actions)"
                : string.Empty;
            sb.AppendLine($"- Army ability tags (all units or at least one) [{string.Join(", ", army.AvailableUnitTags)}]{ctlNote}");
        }

        sb.AppendLine("### Unit details (tactical range applies in battle)");
        if (army.OwnCondition?.OwnRosterVerified==false)
            sb.AppendLine("The published roster differs from the current formation. Refresh before selecting units.");
        else if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17))
            sb.AppendLine("For heal, upgrade or disband, pass units as comma-separated IDs from this army. " +
                "Each price and status is per unit. The game checks the selected group in one order. " +
                "Optional upgradeNames must match the displayed targets in the same order.");
        foreach (var u in army.Units)
        {
            if (u == null || selected != null && !ReferenceEquals(selected, u)) continue;
            string healing = u.HealthRatio < 1f && (u.HealCostKnown == true || u.CanHealNow == true && u.HealCost > 0) && !IsBridgeBrokenHealDiag(army)
                ? $", HealCost={N(u.HealCost)}" : "";
            if (army.OwnerEmpireIndex==view.Meta.EmpireIndex && u.HealthRatio is >0 and <1 &&
                (u.HealCostKnown == true || !string.IsNullOrWhiteSpace(u.HealFailureFlags)))
                healing+=$", HealSelection={(u.CanHealNow == true?"eligible":string.IsNullOrWhiteSpace(u.HealFailureFlags)?"unknown":u.HealFailureFlags)}";
            string upgrade = "";
            if (u.HasUpgrade == true && !string.IsNullOrWhiteSpace(u.UpgradeDefinitionName))
            {
                string reason = !string.IsNullOrWhiteSpace(u.UpgradeBlockedReason) ? u.UpgradeBlockedReason : u.UpgradeFailureFlags;
                string upgradeStatus = u.CanUpgradeNow == true ? "Ready" : !string.IsNullOrWhiteSpace(reason) ? reason : "Unknown";
                string cost = ViewerUnitFacts.Measure(u.UpgradeCostExact,u.UpgradeCost);
                upgrade = $", UpgradeTarget={u.UpgradeDefinitionName}, UpgradeStatus={upgradeStatus}, UpgradeCost={cost}";
                if (army.OwnerEmpireIndex==view.Meta.EmpireIndex && u.HasUpgradeRightHere.HasValue)
                    upgrade+=$", UpgradeRightHere={u.HasUpgradeRightHere?.ToString() ?? "Unknown"}";
            }
            else if (selected != null)
                upgrade = u.UpgradeFailureFlags == "NoUpgradeAvailable" ? ", UpgradeTarget=None" : ", UpgradeTarget=Unknown";
            if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17))
            {
                healing = u.HealthRatio is >0 and <1 ? FormatCareDetailsWithReason(army, u, false) : "";
                upgrade = u.HasUpgrade == true && !string.IsNullOrWhiteSpace(u.UpgradeDefinitionName)
                    ? $", UpgradeTarget={u.UpgradeDefinitionName}" + FormatCareDetailsWithReason(army, u, true)
                    : u.HasUpgrade == false ? ", UpgradeTarget=None" : ", UpgradeTarget=Unknown";
            }
            string movement = u.HasMovementReading() ? ViewerUnitFacts.Measure(u.MovementRatioExact*100m,u.MovementRatio*100f) + "%" : "Unknown";
            string popCostTag = army.OwnerEmpireIndex == view.Meta.EmpireIndex && u.PopCost is int pc && pc >= 0
                ? $", PopCost={pc.ToString(CultureInfo.InvariantCulture)}" : string.Empty;
            sb.AppendLine($"- `unitId={u.UnitGuid}` {OfficialEnglishLocalization.FormatDefinitionLabel(u.LocalizedName, u.DefinitionName)}{EntityNameDisplay.UnitCustomTag(u)} " +
                $"| XP={N(u.Experience)}, Veterancy={N(u.VeterancyLevel)}, Upkeep={ViewerUnitFacts.Measure(u.UpkeepExact,u.Upkeep)}/t{popCostTag}, Vision={N(u.VisionRange)}, TacticalRange={N(u.AttackRange)}, " +
                $"AntiAir={ViewerUnitFacts.Measure(u.AntiAirCombatStrengthExact,u.AntiAirCombatStrength)}, LandSpeed={N(u.LandSpeed)}, NavalSpeed={N(u.NavalSpeed)}, " +
                $"MovementLeft={movement}, Embarked={u.IsEmbarked}{healing}{upgrade}");
            if (army.OwnerEmpireIndex == view.Meta.EmpireIndex && HasSpecialOperation(u))
                sb.AppendLine("  - " + UnitOperations(u, army.AvailableUnitTags) + ". See military targetId=\"operations\".");
            else if (army.OwnerEmpireIndex == view.Meta.EmpireIndex && FormatCombatAbilityTags(u, army.AvailableUnitTags) is { Length: > 0 } combatTags)
                sb.AppendLine($"  - Abilities=[{combatTags}]");
            if (army.OwnerEmpireIndex == view.Meta.EmpireIndex && u.OwnCondition is { } own)
            {
                string unitCombatPropsLine = FormatOwnUnitCombatPropsLine(u, own);
                if (unitCombatPropsLine.Length > 0)
                    sb.AppendLine(unitCombatPropsLine);
                if (selected != null || own.StealthMax > 0 || own.HasPlacedDecoyThisTurn)
                    sb.AppendLine($"  - Detection={N(own.StealthDetection)}, Stealth={N(own.StealthValue)}/{N(own.StealthMax)}, " +
                        $"StealthRegen={V065RenderFacts.FormatEngineNumber(own.StealthRegen, "0.###")}, DecoyPlacedThisTurn={own.HasPlacedDecoyThisTurn}");
                if (army.IsOnWater && (army.CanLostAtSea || army.IsLostAtSea == true))
                    sb.AppendLine($"  - LostAtSeaDamageRatio={N(own.LostAtSeaDamageRatio)} (per-turn max-HP damage ratio while LostAtSea; 1=100%/t, 0=speed penalty only), DeepWaterTurnsBeforeDeath=" +
                        (own.TurnsBeforeDyingInDeepWater is >= 0 and < int.MaxValue ? own.TurnsBeforeDyingInDeepWater.ToString() : "Unknown") +
                        " (unit deep-water timer; 0 while not LostAtSea does not mean immediate sinking — check army IsLostAtSea/DeepWaterTurnsLeft)");
            }
            if (selected != null)
            {
                string tags = u.OwnAbilityTags == null ? "Unknown" :
                    u.OwnAbilityTags.Count == 0 ? "None" : string.Join(", ", u.OwnAbilityTags);
                sb.AppendLine($"  - Unit abilities={tags} (type capabilities only)");
            }
            if (u.HasUpgrade != true || string.IsNullOrWhiteSpace(u.UpgradeDefinitionName) ||
                u.UpgradeDefinitionName != u.UpgradeRequirementsFor || u.UpgradeRequirements == null) continue;
            foreach (var cost in u.UpgradeRequirements)
            {
                if (string.IsNullOrWhiteSpace(cost.ResourceDefinitionName)) continue;
                var ledger = view.Economy.Resources.FirstOrDefault(r =>
                    r.HasAppeared && r.Name == cost.ResourceDefinitionName);
                if (ledger == null)
                {
                    if (!string.IsNullOrWhiteSpace(cost.ResourceName))
                        sb.AppendLine($"  - Upgrade requires {cost.ResourceName} | Minimum={N(cost.MinimalLevelAccess)}, Optimal={N(cost.OptimalLevelAccess)}");
                    continue;
                }
                string title = OfficialEnglishLocalization.ResolveOfficialTitle(ledger.Name, ledger.LocalizedName) ?? ledger.Name;
                sb.AppendLine($"  - Upgrade access {title} | Current={N(ledger.TotalAccessCount)}, " +
                    $"Minimum={N(cost.MinimalLevelAccess)}, Optimal={N(cost.OptimalLevelAccess)}");
            }
        }
    }
}
