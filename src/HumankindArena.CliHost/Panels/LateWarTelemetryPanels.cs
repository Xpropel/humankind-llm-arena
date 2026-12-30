using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>
/// Compact, exact-value panel rendering helpers for <see cref="LateWarTelemetryDto"/>.
/// Strictly preserves native 0/false/negative readings distinct from null ("unknown")
/// and sanitizes all game-sourced strings via <see cref="V065RenderFacts"/>.
/// </summary>
public static partial class LateWarTelemetryPanels
{
    private static string Num(decimal? value) =>
        value.HasValue ? value.Value.ToString("0.######", CultureInfo.InvariantCulture) : "unknown";

    private static string Signed(decimal? value) =>
        value.HasValue ? value.Value.ToString("+0.######;-0.######;0", CultureInfo.InvariantCulture) : "unknown";

    private static string IntVal(int? value) =>
        value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : "unknown";

    private static string UlongVal(ulong? value) =>
        value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : "unknown";

    private static string BoolVal(bool? value) =>
        value.HasValue ? (value.Value ? "true" : "false") : "unknown";

    private static string CleanToken(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "unknown";
        string sanitized = V065RenderFacts.SanitizeRenderedText(value, out _);
        var sb = new StringBuilder(sanitized.Length);
        bool prevSpace = false;
        foreach (char c in sanitized)
        {
            if (c is '\r' or '\n' or '\t')
            {
                if (!prevSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
                continue;
            }
            if (char.IsControl(c)) continue;
            sb.Append(c);
            prevSpace = c == ' ';
        }
        string cleaned = sb.ToString().Trim();
        return cleaned.Length == 0 ? "unknown" : cleaned;
    }

    private static string FormatResourceAccessList(List<ResourceAccessDetailDto>? items)
    {
        if (items == null) return "unknown";
        if (items.Count == 0) return "none";
        var parts = new List<string>(items.Count);
        foreach (var item in items)
        {
            if (item == null) continue;
            string name;
            if (!string.IsNullOrWhiteSpace(item.ResourceDefinitionName))
            {
                name = item.ResourceDefinitionName.IndexOf('(', StringComparison.Ordinal) >= 0
                    ? CleanToken(item.ResourceDefinitionName)
                    : V065RenderFacts.FormatDisplayName(null, item.ResourceDefinitionName, CleanToken(item.Resource));
            }
            else
            {
                name = CleanToken(item.Resource);
            }
            string safeName = CleanToken(name);
            parts.Add($"{safeName}(min={Num(item.MinimalLevelAccessExact)}, opt={Num(item.OptimalLevelAccessExact)})");
        }
        return parts.Count == 0 ? "none" : string.Join("; ", parts);
    }

    private static string FormatStatusLabel(ActiveStatusDto st) =>
        CleanToken(V065RenderFacts.FormatDisplayName(st.LocalizedName, st.DefinitionName, "unknown"));

    private static string FormatStatusDuration(ActiveStatusDto st) =>
        LateTelemetryInlineSummaries.FormatActiveStatusDuration(st);

    private static void AppendEntityStatusRow(StringBuilder sb, EntityActiveStatusesDto? row)
    {
        if (row?.Statuses == null || row.Statuses.Count == 0 || row.EntityGuid is not ulong entityGuid || entityGuid == 0UL) return;

        string kind = CleanToken(row.EntityKind);
        var parts = new List<string>(row.Statuses.Count);
        foreach (var st in row.Statuses)
        {
            string formatted = LateTelemetryInlineSummaries.FormatActiveStatusDisplay(st);
            if (formatted.Length > 0) parts.Add(formatted);
        }

        if (parts.Count > 0)
            sb.AppendLine($"- **Active Statuses** ({kind} `{entityGuid}`): {string.Join("; ", parts)}");
    }

    public static void AppendEntityStatuses(StringBuilder sb, LateWarTelemetryDto? data, ulong entityGuid)
    {
        if (sb == null || data?.OwnArmyStatuses == null || entityGuid == 0UL) return;
        var row = data.OwnArmyStatuses.FirstOrDefault(e => e != null && e.EntityGuid == entityGuid);
        AppendEntityStatusRow(sb, row);
    }

    public static void AppendAirPatrolsAndInfrastructure(StringBuilder sb, LateWarTelemetryDto? data) =>
        AppendAirPatrolsAndInfrastructure(sb, data, view: null);

    public static void AppendAirPatrolsAndInfrastructure(StringBuilder sb, LateWarTelemetryDto? data, EmpireCompleteHumanView? view) =>
        AppendAirPatrolsAndInfrastructure(sb, data, view, policy: null);

    public static void AppendAirPatrolsAndInfrastructure(StringBuilder sb, LateWarTelemetryDto? data, EmpireCompleteHumanView? view, PromptBudgetPolicy? policy)
    {
        if (sb == null || data == null) return;

        var infra = data.OwnAirInfrastructure;
        bool bound=view!=null && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19);
        if (infra != null && (!bound || data.ViewerEmpireIndex==view!.Meta.EmpireIndex &&
            data.Turn==view.Meta.Turn && data.SandboxFrame==view.Meta.SandboxFrame))
        {
            string needs=bound?EnginePanelInspector.AirportUseDetails(view!,data):FormatResourceAccessList(infra.UseAirportResourceAccess);
            string tiles = infra.AirFieldsInProgressTileIndices is { Count: > 0 }
                ? $" (tiles=[{string.Join(", ", infra.AirFieldsInProgressTileIndices)}])"
                : string.Empty;
            sb.AppendLine(
                $"- **Air Infrastructure**: AirFieldsInProgress=`{IntVal(infra.AirFieldsInProgressCount)}`{tiles} | " +
                $"UseAirportResources=`{needs}`");
        }

        var patrols = data.TerritoryAirPatrols;
        if (patrols == null || patrols.Count == 0) return;

        var validPatrols = patrols.Where(p => p != null).ToList();
        if (validPatrols.Count == 0) return;

        if (ShouldGroupAirPatrols(validPatrols))
        {
            AppendGroupedAirPatrols(sb, validPatrols, view, policy);
            return;
        }

        var patrolUnitLabels = view != null ? EnginePanelInspector.BuildOwnPatrolUnitLabels(view) : null;
        sb.AppendLine(AirPatrolsVerboseHeader);
        foreach (var p in validPatrols)
        {
            string ownGuids;
            if (p.OwnPatrollingUnitGuids == null)
            {
                ownGuids = "unknown";
            }
            else if (p.OwnPatrollingUnitGuids.Count == 0)
            {
                ownGuids = "none";
            }
            else if (patrolUnitLabels is { Count: > 0 })
            {
                ownGuids = string.Join("; ", p.OwnPatrollingUnitGuids.Select(ug =>
                    patrolUnitLabels.TryGetValue(ug, out string? resolved)
                        ? resolved
                        : ug.ToString(CultureInfo.InvariantCulture)));
            }
            else
            {
                ownGuids = string.Join(", ", p.OwnPatrollingUnitGuids);
            }
            sb.AppendLine(
                $"  - Terr#{IntVal(p.TerritoryIndex)}: Total=`{IntVal(p.PatrollingUnitCount)}`, " +
                $"OwnUnits=[{ownGuids}], ForeignCount=`{IntVal(p.ForeignPatrollingUnitCount)}`");
        }
    }

    public static void AppendStealthIntelAndSurveillance(StringBuilder sb, LateWarTelemetryDto? data) =>
        AppendStealthIntelAndSurveillance(sb, data, view: null);

    public static void AppendStealthIntelAndSurveillance(StringBuilder sb, LateWarTelemetryDto? data, EmpireCompleteHumanView? view)
    {
        if (sb == null || data == null) return;

        bool expansionDisabled = view?.Diplomacy?.ExpansionActive == false;
        var cap = data.OwnAgentCap;
        if (cap != null)
        {
            string expansionNote = expansionDisabled
                ? " (Diplomacy expansion disabled — Agents & Leverage inactive)"
                : string.Empty;
            sb.AppendLine(
                $"- **Agent Cap & Stealth**: HardCap=`{Num(cap.AgentHardCap)}`, " +
                $"Counted=`{Num(cap.AgentCountingTowardHardCap)}`, Queued=`{Num(cap.OverallQueuedAgent)}`, " +
                $"GlobalStealthDetectBonus=`{Num(cap.StealthDetectionGlobalBonusExact)}`{expansionNote}");
            if (expansionDisabled)
            {
                sb.AppendLine(
                    $"  - Intel Modifiers: SciPerIntel=`{Num(cap.BonusSciencePerIntelCollectExact)}`, " +
                    $"InfPerIntel=`{Num(cap.BonusInfluencePerIntelCollectExact)}`");
            }
            else
            {
                sb.AppendLine(
                    $"  - Intel/Leverage Modifiers: SciPerIntel=`{Num(cap.BonusSciencePerIntelCollectExact)}`, " +
                    $"InfPerIntel=`{Num(cap.BonusInfluencePerIntelCollectExact)}`, " +
                    $"LevPerFlawlessBattleWin=`{Num(cap.BonusLeveragePerBattleWinWithoutLossExact)}`, " +
                    $"LevActionCostMult=`{Num(cap.LeverageActionCostMultiplierExact)}`");
            }
        }

        if (data.EmpireOccupiedCityTerritoryCountExact.HasValue)
        {
            sb.AppendLine(
                $"- **Occupied City Territories (Empire)**: `{Num(data.EmpireOccupiedCityTerritoryCountExact)}`");
        }

        var sightings = data.OwnStealthIntelSightings;
        if (sightings is { Count: > 0 })
        {
            sb.AppendLine("- **Stealth Intel Sightings**:");
            foreach (var s in sightings)
            {
                if (s == null) continue;
                string coords = s.Column.HasValue && s.Row.HasValue
                    ? $"({s.Column.Value},{s.Row.Value}) "
                    : string.Empty;
                string empire = s.EmpireIndex.HasValue ? $"E{s.EmpireIndex.Value}" : "unknown";
                sb.AppendLine($"  - {coords}tile=`{IntVal(s.TileIndex)}` | Empire=`{empire}`");
            }
        }

        var alerts = data.OwnSettlementSurveillance?
            .Where(s => s != null &&
                        (s.IsManipulated == true ||
                         s.CrisisActive == true))
            .ToList();
        if (alerts is { Count: > 0 })
        {
            sb.AppendLine("- **Settlement Surveillance Alerts**:");
            foreach (var s in alerts)
            {
                sb.AppendLine(
                    $"  - Settlement `{UlongVal(s.SettlementGuid)}`: Manipulated=`{BoolVal(s.IsManipulated)}`, " +
                    $"CrisisActive=`{BoolVal(s.CrisisActive)}`");
            }
        }
    }

    private static string FormatOwnArmyStealthReadings(ArmyCompleteState? ownArmy)
    {
        if (ownArmy == null) return string.Empty;
        var parts = new List<string>(3);
        if (ownArmy.StealthMax is float smax && float.IsFinite(smax) && smax > 0f && !V065RenderFacts.IsEngineSentinel(smax))
        {
            string sval = ownArmy.StealthValue is float sv && float.IsFinite(sv) && sv >= 0f && !V065RenderFacts.IsEngineSentinel(sv)
                ? V065RenderFacts.FormatEngineNumber(sv, "0.###")
                : "unknown";
            parts.Add($"Stealth={sval}/{V065RenderFacts.FormatEngineNumber(smax, "0.###")}");
        }
        else
        {
            string mixed = FormatMixedStackDepletedStealthUnits(ownArmy);
            if (mixed.Length > 0) parts.Add(mixed);
        }
        if (ownArmy.OwnCondition?.TurnsToReplenishStealth is int tr && tr >= 0 && tr < int.MaxValue)
            parts.Add($"TurnsToReplenish={tr}t");
        return parts.Count > 0 ? string.Join(", ", parts) : string.Empty;
    }

    private static void AppendArmyStealthRow(
        StringBuilder sb,
        ArmyStealthDetailDto stealth,
        string? armyTag = null,
        ArmyCompleteState? ownArmy = null,
        bool omitDefaultFlags = false)
    {
        string tag = !string.IsNullOrEmpty(armyTag)
            ? armyTag
            : (stealth.ArmyGuid is ulong ag && ag != 0UL ? $"`armyId={ag}`" : "`armyId=unknown`");
        var fields = new List<string>(8)
        {
            $"Uncovered=`{CleanToken(stealth.UncoveredCauseFlags)}`"
        };
        string ownStealth = FormatOwnArmyStealthReadings(ownArmy);
        if (ownStealth.Length > 0)
            fields.Add(ownStealth);
        if (!omitDefaultFlags || stealth.IsWatchingCity != false)
            fields.Add($"WatchingCity=`{BoolVal(stealth.IsWatchingCity)}`");
        if (!omitDefaultFlags || stealth.IsDecoy != false)
            fields.Add($"Decoy=`{BoolVal(stealth.IsDecoy)}`");
        if (!omitDefaultFlags || stealth.IsTrespassingFatal != false)
            fields.Add($"TrespassFatal=`{BoolVal(stealth.IsTrespassingFatal)}`");
        if (!omitDefaultFlags || stealth.SpyHuntedDamageRatioExact != 0m)
            fields.Add($"SpyHuntDmgRatio=`{Num(stealth.SpyHuntedDamageRatioExact)}`");
        if (!omitDefaultFlags || stealth.IsSpyHuntedFatal != false)
            fields.Add($"SpyHuntFatal=`{BoolVal(stealth.IsSpyHuntedFatal)}`");
        if (stealth.QueuedPathTileIndices is { Count: > 0 })
            fields.Add($"QueuedPathTiles=[{string.Join("->", stealth.QueuedPathTileIndices)}]");
        sb.AppendLine($"- **Army Stealth & Attrition** ({tag}): {string.Join(", ", fields)}");
    }

    private static void AppendOwnArmyDepletedStealthFallbackRow(StringBuilder sb, ArmyCompleteState ownArmy, string? armyTag = null)
    {
        string ownStealth = FormatOwnArmyStealthReadings(ownArmy);
        if (ownStealth.Length == 0) return;
        string tag = string.IsNullOrEmpty(armyTag) ? $"`armyId={ownArmy.ArmyGuid}`" : armyTag;
        var extras = new List<string>(2);
        if (ownArmy.OwnCondition?.StealthRegen is float sr && float.IsFinite(sr) && !V065RenderFacts.IsEngineSentinel(sr))
            extras.Add($"StealthRegen={V065RenderFacts.FormatEngineNumber(sr, "0.###")}");
        string rawFlags = ownArmy.OwnCondition?.StealthRegenFailures?.Trim() ?? string.Empty;
        if (rawFlags.Length > 0 && !string.Equals(rawFlags, "None", StringComparison.OrdinalIgnoreCase))
            extras.Add($"RegenFailures=`{CleanToken(rawFlags)}`");
        string suffix = extras.Count > 0 ? ", " + string.Join(", ", extras) : string.Empty;
        sb.AppendLine($"- **Army Stealth** ({tag}): {ownStealth}{suffix}");
    }

    private static void AppendUnitAttritionRow(StringBuilder sb, UnitAttritionDetailDto u) =>
        AppendUnitAttritionRow(sb, u, commonHealResources: null);

    private static void AppendUnitAttritionRow(StringBuilder sb, UnitAttritionDetailDto u, string? commonHealResources, bool omitDefaultFlags = false)
    {
        string healRes;
        if (commonHealResources == null)
        {
            healRes = u.HealResourceAccess is { Count: > 0 }
                ? $", HealResources=`{FormatResourceAccessList(u.HealResourceAccess)}`"
                : string.Empty;
        }
        else if (u.HealResourceAccess == null)
        {
            healRes = ", HealResources=`unknown`";
        }
        else if (u.HealResourceAccess.Count == 0)
        {
            healRes = ", HealResources=`none`";
        }
        else
        {
            string formatted = FormatResourceAccessList(u.HealResourceAccess);
            healRes = string.Equals(formatted, commonHealResources, StringComparison.Ordinal)
                ? string.Empty
                : $", HealResources=`{formatted}`";
        }
        var fields = new List<string>(6) { $"HP=`{Num(u.HitpointsExact)}`" };
        if (!omitDefaultFlags || u.TrespassingDamageExact != 0m)
            fields.Add($"TrespassDmg=`{Num(u.TrespassingDamageExact)}`");
        if (!omitDefaultFlags || u.LostAtSeaDamageExact != 0m)
            fields.Add($"LostAtSeaDmg=`{Num(u.LostAtSeaDamageExact)}`");
        if (!omitDefaultFlags || u.SpyHuntDamageExact != 0m)
            fields.Add($"SpyHuntDmg=`{Num(u.SpyHuntDamageExact)}`");
        if (!omitDefaultFlags || u.MoneyOnDisbandExact != 0m)
            fields.Add($"DisbandMoney=`{Num(u.MoneyOnDisbandExact)}`");
        if (!omitDefaultFlags || u.IsStealthForBattle != false)
            fields.Add($"StealthForBattle=`{BoolVal(u.IsStealthForBattle)}`");
        sb.AppendLine($"  - Unit `{UlongVal(u.UnitGuid)}`: {string.Join(", ", fields)}{healRes}");
    }

    public static void AppendUnitAttritionAndArmyStealth(StringBuilder sb, LateWarTelemetryDto? data, ulong armyGuid)
    {
        if (sb == null || data == null || armyGuid == 0UL) return;

        var stealth = data.OwnArmyStealthDetails?.FirstOrDefault(a => a != null && a.ArmyGuid == armyGuid);
        if (stealth != null) AppendArmyStealthRow(sb, stealth);

        var units = data.OwnUnitAttritionDetails?
            .Where(u => u != null && u.OwnerCollectionGuid == armyGuid)
            .ToList();
        if (units == null || units.Count == 0) return;
        foreach (var u in units) AppendUnitAttritionRow(sb, u);
    }

    private static void AppendSettlementSurveillanceRow(StringBuilder sb, SettlementSurveillanceDto surv, string? cityTag = null)
    {
        string tag = surv.SettlementGuid is not ulong settlementGuid || settlementGuid == 0UL ? "settlement unavailable" :
            string.IsNullOrEmpty(cityTag) ? $"`settlementId={settlementGuid}`" : cityTag;
        var crisisParts = new List<string> { $"CrisisActive=`{BoolVal(surv.CrisisActive)}`" };
        if (surv.CrisisTurnsBeforeNextMigration.HasValue)
            crisisParts.Add($"NextMigration=`{IntVal(surv.CrisisTurnsBeforeNextMigration)}t`");
        if (surv.CrisisMinorEmpireIndex.HasValue)
            crisisParts.Add($"CrisisMinor=`E{surv.CrisisMinorEmpireIndex.Value}`");
        if (surv.OccupiedCityTerritoryCount.HasValue)
            crisisParts.Add($"OccupiedTerritories=`{Num(surv.OccupiedCityTerritoryCount)}`");

        sb.AppendLine(
            $"- **Surveillance & Crisis** ({tag}): " +
            $"Manipulated=`{BoolVal(surv.IsManipulated)}`, " +
            $"{string.Join(", ", crisisParts)}");
        sb.AppendLine(
            $"  - Garrison/Stealth Modifiers: MilitiaSizeMult=`{Num(surv.MilitiaSizeMultiplierExact)}`, " +
            $"MilitiaVeterancy=`{Num(surv.MilitiaVeterancyLevel)}`, " +
            $"StealthDetectBonus=`{Num(surv.StealthDetectionFactorBonusExact)}`");
    }

    private static void AppendDistrictCombatGroup(StringBuilder sb, ulong settlementGuid, List<DistrictCombatDetailDto> districts, string? cityTag = null, bool omitDefaultFlags = false)
    {
        if (districts.Count == 0) return;
        string tag = settlementGuid == 0 ? "settlement unavailable" :
            string.IsNullOrEmpty(cityTag) ? $"`settlementId={settlementGuid}`" : cityTag;
        sb.AppendLine(
            $"- **District Fortification & Combat** ({tag}, count=`{districts.Count}`; " +
            "`AntiAir` = DistrictAntiAir, district-only; total territory AA incl. patrolling units via " +
            "`view_panel(tab=\"military\", targetId=\"anti_air:<terrIdx>\")`):");
        foreach (var d in districts)
        {
            if (LateMapVisibility.PublicDistrictCard(d))
            {
                AppendForeignDistrict(sb,d);
                continue;
            }
            var extra = new StringBuilder();
            if (d.FortificationHealthRegenExact.HasValue)
                extra.Append($", FortRegen=`{Num(d.FortificationHealthRegenExact)}`");
            string rawStatus = d.DistrictStatus?.Trim() ?? string.Empty;
            if (rawStatus.Length > 0 &&
                !string.Equals(rawStatus, "Normal", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(rawStatus, "None", StringComparison.OrdinalIgnoreCase))
                extra.Append($", Status=`{CleanToken(rawStatus)}`");
            string rawInactive = d.InactiveFlags?.Trim() ?? string.Empty;
            if (rawInactive.Length > 0 && !string.Equals(rawInactive, "None", StringComparison.OrdinalIgnoreCase))
                extra.Append($", Inactive=`{CleanToken(rawInactive)}`");
            var flags = new StringBuilder();
            if (!omitDefaultFlags || d.HasTrainStation != false)
                flags.Append($", Rail=`{BoolVal(d.HasTrainStation)}`");
            if (!omitDefaultFlags || d.AllowsShipping != false)
                flags.Append($", Shipping=`{BoolVal(d.AllowsShipping)}`");
            if (!omitDefaultFlags || d.IsHolySite != false)
                flags.Append($", HolySite=`{BoolVal(d.IsHolySite)}`");
            sb.AppendLine(
                $"  - District `{UlongVal(d.DistrictGuid)}` @ tile=`{IntVal(d.TileIndex)}` (Own=`{BoolVal(d.IsOwnedByViewer)}`): " +
                $"FortHP=`{Num(d.FortificationHealthRatioExact)}`, FortBonus=`{Num(d.FortificationBonusExact)}`, " +
                $"AntiAir=`{Num(d.AntiAirCombatStrengthExact)}`, BombardMult=`{Num(d.BombardmentDamageMultiplierExact)}`{flags}{extra}");
        }
    }

    public static void AppendSettlementCrisisAndFortification(StringBuilder sb, LateWarTelemetryDto? data, ulong settlementGuid)
    {
        if (sb == null || data == null || settlementGuid == 0UL) return;

        var surv = data.OwnSettlementSurveillance?.FirstOrDefault(s => s != null && s.SettlementGuid == settlementGuid);
        if (surv != null) AppendSettlementSurveillanceRow(sb, surv);

        var districts = data.DistrictCombatDetails?
            .Where(d => d != null && d.SettlementGuid == settlementGuid)
            .ToList();
        if (districts is { Count: > 0 }) AppendDistrictCombatGroup(sb, settlementGuid, districts);
    }

    public static void AppendDiplomaticExhaustionAndLogs(StringBuilder sb, LateWarTelemetryDto? data, int otherEmpireIndex)
    {
        if (sb == null || data?.DiplomaticExhaustionAndLogs == null || otherEmpireIndex < 0) return;

        var row = data.DiplomaticExhaustionAndLogs.FirstOrDefault(r => r != null && r.OtherEmpireIndex == otherEmpireIndex);
        if (row == null) return;

        string timeoutPart = string.Empty;
        if (row.TimeoutEndTurn is int endTurn)
        {
            bool expired = endTurn >= 0 && data.Turn is int curTurn && curTurn >= 0 && endTurn <= curTurn &&
                           row.NumberOfTurnsBeforeCanProposeAgain is not > 0;
            timeoutPart = expired
                ? $"TimeoutEndTurn=T{IntVal(endTurn)} (expired) [ProposalCooldownEnds: proposal cooldown elapsed; not an expiring treaty] [EmbassyProposalCooldown: target=E{IntVal(otherEmpireIndex)}; native timer does not name proposal type (unknown/unlinked); respondable=false; not an incoming/pending offer], "
                : endTurn >= 0
                    ? $"TimeoutEndTurn=`{IntVal(endTurn)}` [ProposalCooldownEnds: can propose again after this turn; not an expiring treaty] [EmbassyProposalCooldown: target=E{IntVal(otherEmpireIndex)}; native timer does not name proposal type (unknown/unlinked); respondable=false; not an incoming/pending offer], "
                    : $"TimeoutEndTurn=`unknown` [ProposalCooldownEnds: proposal cooldown turn unknown; not an expiring treaty] [EmbassyProposalCooldown: target=E{IntVal(otherEmpireIndex)}; native timer does not name proposal type (unknown/unlinked); respondable=false; not an incoming/pending offer], ";
        }
        bool cooldownActive = (row.TimeoutEndTurn is int et && et >= 0 && !(data.Turn is int ct2 && ct2 >= 0 && et <= ct2 && row.NumberOfTurnsBeforeCanProposeAgain is not > 0)) ||
            row.NumberOfTurnsBeforeCanProposeAgain is > 0;
        string advisoryCooldownNote = cooldownActive
            ? " [Advisory timer: check Available diplomacy Actions / CanAfford per verb; does not necessarily block ProposeEndWarTreaty]"
            : string.Empty;
        sb.AppendLine(
            $"- **Diplomatic Exhaustion & Timeout** (E{otherEmpireIndex}): " +
            timeoutPart +
            (row.NumberOfTurnsBeforeCanProposeAgain.HasValue || !row.TimeoutEndTurn.HasValue
                ? (!row.TimeoutEndTurn.HasValue && row.NumberOfTurnsBeforeCanProposeAgain is > 0
                    ? $"TurnsBeforeCanProposeAgain=`{IntVal(row.NumberOfTurnsBeforeCanProposeAgain)}` [EmbassyProposalCooldown: target=E{IntVal(otherEmpireIndex)}; native timer does not name proposal type (unknown/unlinked); respondable=false; not an incoming/pending offer], "
                    : $"TurnsBeforeCanProposeAgain=`{IntVal(row.NumberOfTurnsBeforeCanProposeAgain)}`, ")
                : "") +
            $"OwnWarScoreGlobalMult=`{Num(row.WarScoreGlobalMultiplierExact)}`{advisoryCooldownNote}");
        sb.AppendLine(
            $"  - All-Out War: ZeroWSTurns=`{IntVal(row.AllOutWarTurnsAtZeroWarSupport)}`, " +
            $"WhitePeaceRefused=`{IntVal(row.AllOutWarWhitePeaceRefusedCount)}`, " +
            $"SurrenderRefused=`{IntVal(row.AllOutWarSurrenderRefusedCount)}`, " +
            $"OwnNoMoralTurns=`{IntVal(row.AllOutWarTurnsWithoutMoral)}`, " +
            $"OtherNoMoralTurns=`{IntVal(row.AllOutWarOtherTurnsWithoutMoral)}`, " +
            $"MoralPenalty=`{Num(row.AllOutWarMoralPenaltyExact)}`, " +
            $"StabilityPenaltyMult=`{Num(row.AllOutWarStabilityPenaltyMultiplierExact)}`");

        if (row.RecentLogEntries == null || row.RecentLogEntries.Count == 0) return;

        sb.AppendLine($"  - Recent Diplomatic Log ({row.RecentLogEntries.Count} entries):");
        foreach (var log in row.RecentLogEntries.OrderByDescending(entry => entry?.TurnNumber))
        {
            if (log == null) continue;
            string turn = log.TurnNumber.HasValue ? $"T{log.TurnNumber.Value}" : "T?";
            string init = log.InitiatorEmpireIndex.HasValue ? $"E{log.InitiatorEmpireIndex.Value}" : "unknown";
            string type = CleanToken(log.LogEntryType);
            bool hasInfluence = !string.IsNullOrWhiteSpace(log.InfluenceType) &&
                                !string.Equals(log.InfluenceType, "None", StringComparison.OrdinalIgnoreCase);
            string sec = log.SecondaryParameter.HasValue && log.SecondaryParameter.Value != 0
                ? $", Sec={log.SecondaryParameter.Value.ToString(CultureInfo.InvariantCulture)}"
                : string.Empty;
            string argBody;
            if (string.Equals(type, "InfluenceEvent", StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrWhiteSpace(log.DiplomaticParameterName) &&
                (!log.DiplomaticParameter.HasValue || log.DiplomaticParameter.Value == 0) &&
                hasInfluence)
            {
                argBody = $"`{CleanToken(log.InfluenceType)}`{sec}";
            }
            else
            {
                string param = !string.IsNullOrWhiteSpace(log.DiplomaticParameterName)
                    ? CleanToken(log.DiplomaticParameterName)
                    : IntVal(log.DiplomaticParameter);
                string influence = hasInfluence ? $", Influence={CleanToken(log.InfluenceType)}" : string.Empty;
                argBody = $"`{param}`{influence}{sec}";
            }
            sb.AppendLine(
                $"    - {turn} {init}: `{type}`({argBody}) " +
                $"MoralDelta=[Init=`{Signed(log.InitiatorMoralDeltaExact)}`, Other=`{Signed(log.OtherMoralDeltaExact)}`]");
        }
    }

    private static Dictionary<ulong, string> BuildCityTags(EmpireCompleteHumanView? view) =>
        (view?.Settlements ?? Enumerable.Empty<SettlementCompleteState>())
            .Where(s => s != null && s.SettlementGuid > 0UL && !string.IsNullOrWhiteSpace(s.Name))
            .GroupBy(s => s.SettlementGuid)
            .ToDictionary(g => g.Key, g => $"{CleanToken(g.First().Name)} (`settlementId={g.Key}`)");

    private static Dictionary<ulong, string> BuildArmyTags(EmpireCompleteHumanView? view) =>
        (view?.Military?.OwnArmies ?? Enumerable.Empty<ArmyCompleteState>())
            .Where(a => a != null && a.ArmyGuid > 0UL)
            .GroupBy(a => a.ArmyGuid)
            .ToDictionary(g => g.Key, g => g.First().Column >= 0 && g.First().Row >= 0
                ? $"`armyId={g.Key}` @({g.First().Column},{g.First().Row})" : $"`armyId={g.Key}`");

    private static Dictionary<ulong, float> BuildUnitHealthRatios(EmpireCompleteHumanView? view)
    {
        var map = new Dictionary<ulong, float>();
        if (view?.Military == null) return map;
        var allUnits = (view.Military.OwnArmies ?? Enumerable.Empty<ArmyCompleteState>()).SelectMany(a => a?.Units ?? Enumerable.Empty<UnitCompleteState>())
            .Concat((view.Military.OwnSquadrons ?? Enumerable.Empty<SquadronCompleteState>()).SelectMany(sq => sq?.Units ?? Enumerable.Empty<UnitCompleteState>()));
        foreach (var u in allUnits)
            if (u?.UnitGuid is ulong id && id > 0UL && u.HealthRatio.HasValue) map[id] = u.HealthRatio.Value;
        return map;
    }

    private static Dictionary<ulong, ArmyCompleteState> BuildOwnArmiesById(EmpireCompleteHumanView? view)
    {
        var map = new Dictionary<ulong, ArmyCompleteState>();
        if (view?.Meta == null || view.Meta.EmpireIndex < 0 || view.Military?.OwnArmies == null)
            return map;
        int seat = view.Meta.EmpireIndex;
        foreach (var a in view.Military.OwnArmies)
            if (a != null && a.ArmyGuid > 0UL && a.OwnerEmpireIndex == seat && !map.ContainsKey(a.ArmyGuid))
                map[a.ArmyGuid] = a;
        return map;
    }

    private static bool HasDepletedOrReplenishingOwnStealth(ArmyCompleteState? army)
    {
        if (army == null) return false;
        bool depleted = army.StealthMax is float max && float.IsFinite(max) && max > 0f &&
                        !V065RenderFacts.IsEngineSentinel(max) &&
                        army.StealthValue is float val && float.IsFinite(val) && val >= 0f &&
                        !V065RenderFacts.IsEngineSentinel(val) && val < max;
        bool replenishing = army.OwnCondition?.TurnsToReplenishStealth is int tr && tr > 0 && tr < int.MaxValue;
        bool unitDepleted = army.Units != null && army.Units.Any(IsOwnUnitStealthDepleted);
        return depleted || replenishing || unitDepleted;
    }

    private static bool IsActiveStealth(ArmyStealthDetailDto a, ArmyCompleteState? ownArmy = null) =>
        (!string.IsNullOrWhiteSpace(a.UncoveredCauseFlags) && !string.Equals(a.UncoveredCauseFlags.Trim(), "None", StringComparison.OrdinalIgnoreCase)) ||
        a.IsWatchingCity == true || a.IsDecoy == true || a.IsTrespassingFatal == true ||
        a.SpyHuntedDamageRatioExact is > 0m || a.IsSpyHuntedFatal == true ||
        a.QueuedPathTileIndices is { Count: > 0 } ||
        HasDepletedOrReplenishingOwnStealth(ownArmy);

    private static bool IsNoteworthyDistrict(DistrictCombatDetailDto d) =>
        d.FortificationBonusDisplay!=null || d.FortificationBonusExact is > 0m ||
        (d.FortificationHealthRatioExact is > 0m and < 1m) ||
        d.AntiAirCombatStrengthExact is > 0m || (d.BombardmentDamageMultiplierExact is decimal bm && bm != 1m) ||
        d.HasTrainStation == true || d.AllowsShipping == true || d.IsHolySite == true ||
        (!string.IsNullOrWhiteSpace(d.DistrictStatus) && !string.Equals(d.DistrictStatus.Trim(), "Normal", StringComparison.OrdinalIgnoreCase) && !string.Equals(d.DistrictStatus.Trim(), "None", StringComparison.OrdinalIgnoreCase)) ||
        (!string.IsNullOrWhiteSpace(d.InactiveFlags) && !string.Equals(d.InactiveFlags.Trim(), "None", StringComparison.OrdinalIgnoreCase));

    private static bool IsActiveSurveillance(SettlementSurveillanceDto s) =>
        s.IsManipulated == true || s.CrisisActive == true || s.OccupiedCityTerritoryCount is > 0m;

    public static void AppendActiveStealthDetails(StringBuilder sb, EmpireCompleteHumanView? view, LateWarTelemetryDto? data)
    {
        if (sb == null || data == null) return;
        var armyTags = BuildArmyTags(view);
        var ownArmies = BuildOwnArmiesById(view);
        var valid = (data.OwnArmyStealthDetails ?? Enumerable.Empty<ArmyStealthDetailDto>())
            .Where(a => a?.ArmyGuid is > 0UL)
            .ToList();
        var seen = new HashSet<ulong>(valid.Select(a => a.ArmyGuid!.Value));
        var active = valid.Where(a => IsActiveStealth(a, ownArmies.GetValueOrDefault(a.ArmyGuid!.Value))).ToList();
        int baseline = valid.Count - active.Count;
        foreach (var a in active)
        {
            ulong ag = a.ArmyGuid!.Value;
            AppendArmyStealthRow(sb, a, armyTags.GetValueOrDefault(ag), ownArmies.GetValueOrDefault(ag));
        }
        var extraOwnDepleted = ownArmies.Values
            .Where(a => !seen.Contains(a.ArmyGuid) && HasDepletedOrReplenishingOwnStealth(a))
            .ToList();
        foreach (var a in extraOwnDepleted)
            AppendOwnArmyDepletedStealthFallbackRow(sb, a, armyTags.GetValueOrDefault(a.ArmyGuid));
        if (active.Count == 0 && extraOwnDepleted.Count == 0 && valid.Count > 0 && valid.Count <= 3)
        {
            foreach (var a in valid)
            {
                ulong ag = a.ArmyGuid!.Value;
                AppendArmyStealthRow(sb, a, armyTags.GetValueOrDefault(ag), ownArmies.GetValueOrDefault(ag));
            }
        }
        else if (baseline > 0)
        {
            sb.AppendLine($"- **Army Stealth (Baseline)**: {baseline} armies without highlighted activity — full list via `targetId=\"late_war:stealth\"`");
        }
    }
}
