using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LateWarTelemetryPanels
{
    private const string AirPatrolsVerboseHeader = "- **Air Patrols (Own & Live-Visible Territories)**:";
    private const int LegacyMaxAirPatrolTerrSample = 10;
    private const int LegacyMaxDistrictLabelsPerGroup = 4;

    private static bool IsGroupableStatusState(string? state)
    {
        if (string.IsNullOrWhiteSpace(state)) return true;
        string trimmed = state.Trim();
        return string.Equals(trimmed, "Running", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(trimmed, "TimedOut", StringComparison.OrdinalIgnoreCase);
    }

    private static string PluralizeEntityKind(string kind) =>
        kind.Equals("Army", StringComparison.OrdinalIgnoreCase) ? "Armies"
        : kind.Equals("City", StringComparison.OrdinalIgnoreCase) ? "Cities"
        : $"{kind}s";

    private static bool IsBaselineUncoveredFlags(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return true;
        foreach (string part in raw.Split(new[] { '|', ',' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string tok = part.Trim();
            if (tok.Length == 0) continue;
            if (!string.Equals(tok, "None", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(tok, "NoUnitsCanBeStealth", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(tok, "SomeUnitsCannotBeStealth", StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    private static bool IsOwnUnitStealthDepleted(UnitCompleteState? unit) =>
        unit?.OwnCondition is { StealthMax: float uMax, StealthValue: float uVal } &&
        float.IsFinite(uMax) && uMax > 0f && !V065RenderFacts.IsEngineSentinel(uMax) &&
        float.IsFinite(uVal) && uVal >= 0f && !V065RenderFacts.IsEngineSentinel(uVal) &&
        uVal < uMax;

    private static string FormatMixedStackDepletedStealthUnits(ArmyCompleteState ownArmy)
    {
        if (ownArmy.Units == null || ownArmy.Units.Count == 0) return string.Empty;
        var depletedUnits = new List<UnitCompleteState>();
        bool hasNonStealthUnit = false;
        foreach (var u in ownArmy.Units)
        {
            if (u == null) continue;
            if (IsOwnUnitStealthDepleted(u)) depletedUnits.Add(u);
            if (!(u.OwnCondition?.StealthMax is float um && float.IsFinite(um) && um > 0f && !V065RenderFacts.IsEngineSentinel(um)))
                hasNonStealthUnit = true;
        }
        if (depletedUnits.Count == 0) return string.Empty;

        bool isMixedStack = (ownArmy.StealthMax is float am && float.IsFinite(am) && am == 0f) || hasNonStealthUnit;
        var items = new List<string>(depletedUnits.Count);
        foreach (var u in depletedUnits)
        {
            var cond = u.OwnCondition!;
            string idPrefix = u.UnitGuid is ulong uid && uid > 0UL ? $"unitId={uid} " : string.Empty;
            string? title = OfficialEnglishLocalization.ResolveOfficialTitle(u.DefinitionName, u.LocalizedName);
            string rawName = !string.IsNullOrWhiteSpace(title)
                ? title!
                : (!string.IsNullOrWhiteSpace(u.LocalizedName) ? u.LocalizedName : (u.DefinitionName ?? "Unit"));
            string name = CleanToken(rawName);
            if (name == "unknown") name = "Unit";
            string sval = V065RenderFacts.FormatEngineNumber(cond.StealthValue!.Value, "0.###");
            string smax = V065RenderFacts.FormatEngineNumber(cond.StealthMax!.Value, "0.###");
            var noteParts = new List<string>(2);
            if (cond.StealthRegen is float sr && float.IsFinite(sr) && !V065RenderFacts.IsEngineSentinel(sr))
                noteParts.Add($"Regen={V065RenderFacts.FormatEngineNumber(sr, "+0.###;-0.###;0")}");
            if (isMixedStack)
                noteParts.Add("split from non-stealth units to stealth");
            string note = noteParts.Count > 0 ? $" ({string.Join("; ", noteParts)})" : string.Empty;
            items.Add($"{idPrefix}{name} {sval}/{smax}{note}");
        }
        return $"{(isMixedStack ? "MixedStackStealthUnits" : "StealthUnits")}=[{string.Join("; ", items)}]";
    }

    private static bool IsCompactActiveStealth(ArmyStealthDetailDto a, ArmyCompleteState? ownArmy = null) =>
        !IsBaselineUncoveredFlags(a.UncoveredCauseFlags) ||
        a.IsWatchingCity == true || a.IsDecoy == true || a.IsTrespassingFatal == true ||
        a.SpyHuntedDamageRatioExact is > 0m || a.IsSpyHuntedFatal == true ||
        a.QueuedPathTileIndices is { Count: > 0 } ||
        HasDepletedOrReplenishingOwnStealth(ownArmy);

    private static bool IsUnitDamagedOrTakingAttrition(UnitAttritionDetailDto u, Dictionary<ulong, float> healthRatios) =>
        u.TrespassingDamageExact is > 0m || u.LostAtSeaDamageExact is > 0m || u.SpyHuntDamageExact is > 0m ||
        (u.UnitGuid.HasValue && healthRatios.TryGetValue(u.UnitGuid.Value, out float hr) ? hr < 1f : u.HitpointsExact is < 100m);

    private static bool ShouldHighlightNonZeroDisband(
        IReadOnlyList<UnitAttritionDetailDto> unitList,
        Dictionary<ulong, float> healthRatios)
    {
        int zeroDisband = 0, nonZeroDisband = 0;
        foreach (var u in unitList)
        {
            if (IsUnitDamagedOrTakingAttrition(u, healthRatios)) continue;
            if (u.MoneyOnDisbandExact == 0m) zeroDisband++;
            else if (u.MoneyOnDisbandExact is > 0m) nonZeroDisband++;
        }
        return zeroDisband > 0 && zeroDisband > nonZeroDisband;
    }

    private static bool IsCompactNoteworthyUnit(
        UnitAttritionDetailDto u,
        Dictionary<ulong, float> healthRatios,
        bool highlightNonZeroDisband) =>
        IsUnitDamagedOrTakingAttrition(u, healthRatios) ||
        (highlightNonZeroDisband && u.MoneyOnDisbandExact is > 0m);

    private static string? AppendCommonHealResourcesLegend(StringBuilder sb, IReadOnlyList<UnitAttritionDetailDto> units)
    {
        if (units.Count < 2) return null;
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var u in units)
        {
            if (u.HealResourceAccess is not { Count: > 0 }) continue;
            string key = FormatResourceAccessList(u.HealResourceAccess);
            if (key.Length == 0 || key == "none" || key == "unknown") continue;
            counts[key] = counts.TryGetValue(key, out int c) ? c + 1 : 1;
        }
        string? best = null;
        int bestCount = 0;
        foreach (var kv in counts)
        {
            if (kv.Value > bestCount || (kv.Value == bestCount && best != null && string.CompareOrdinal(kv.Key, best) < 0))
            {
                best = kv.Key;
                bestCount = kv.Value;
            }
        }
        if (best == null || bestCount < 2) return null;
        sb.AppendLine(
            $"- **Common HealResources** (shared by {bestCount}/{units.Count} listed units; units with different/no heal resources noted inline): `{best}`");
        return best;
    }

    private static int AdvancePastLine(string text, int start)
    {
        int nl = text.IndexOf('\n', start);
        return nl >= 0 ? nl + 1 : text.Length;
    }

    private static void CompactAirPatrolBlockIfNeeded(StringBuilder sb, LateWarTelemetryDto data, PromptBudgetPolicy? policy = null)
    {
        var valid = data.TerritoryAirPatrols?.Where(p => p != null).ToList();
        if (valid == null || valid.Count < 6) return;

        var ownTerrs = new List<string>();
        var ownUnitGuids = new HashSet<ulong>();
        int ownUnitFallbackCount = 0;
        int knownForeign = 0;
        int unknownForeign = 0;

        foreach (var p in valid)
        {
            if (p.OwnPatrollingUnitGuids is { Count: > 0 })
            {
                ownTerrs.Add(IntVal(p.TerritoryIndex));
                foreach (ulong ug in p.OwnPatrollingUnitGuids)
                {
                    if (ug > 0UL) ownUnitGuids.Add(ug);
                    else ownUnitFallbackCount++;
                }
            }
            if (p.ForeignPatrollingUnitCount.HasValue) knownForeign += p.ForeignPatrollingUnitCount.Value;
            else unknownForeign++;
        }

        int ownUnitTotal = ownUnitGuids.Count + ownUnitFallbackCount;
        string ownPart;
        if (ownTerrs.Count == 0)
        {
            ownPart = "0 own units";
        }
        else
        {
            int maxSample = policy?.IsHighCapacity == true ? int.MaxValue : LegacyMaxAirPatrolTerrSample;
            string sample = string.Join(", ", ownTerrs.Take(maxSample));
            string more = ownTerrs.Count > maxSample ? $", ... (+{ownTerrs.Count - maxSample} more)" : string.Empty;
            ownPart = $"{ownUnitTotal} own units across Terr#[{sample}{more}]";
        }

        string foreignPart = unknownForeign > 0
            ? $"visible foreign={knownForeign} ({unknownForeign} terrs unknown)"
            : $"visible foreign={knownForeign}";
        string summaryLine =
            $"- **Air Patrols**: {valid.Count} territories covered ({ownPart}, {foreignPart}) — full per-territory table via `targetId=\"patrols\"`";

        string current = sb.ToString();
        int headerIdx = current.IndexOf(AirPatrolsVerboseHeader, StringComparison.Ordinal);
        if (headerIdx >= 0)
        {
            int pos = AdvancePastLine(current, headerIdx);
            while (pos < current.Length && current.AsSpan(pos).StartsWith("  - ", StringComparison.Ordinal))
                pos = AdvancePastLine(current, pos);
            sb.Remove(headerIdx, pos - headerIdx);
            sb.Insert(headerIdx, summaryLine + Environment.NewLine);
        }
        else
        {
            sb.AppendLine(summaryLine);
        }
    }

    private static bool ShouldGroupAirPatrols(List<TerritoryAirPatrolDto> validPatrols)
    {
        if (validPatrols.Count < 4) return false;
        var seenUnits = new HashSet<ulong>();
        foreach (var p in validPatrols)
        {
            if (p.OwnPatrollingUnitGuids is not { Count: > 0 }) continue;
            var perTerr = new HashSet<ulong>();
            foreach (ulong ug in p.OwnPatrollingUnitGuids)
            {
                if (ug == 0UL || !perTerr.Add(ug)) continue;
                if (!seenUnits.Add(ug))
                    return true;
            }
        }
        return false;
    }

    private static void AppendGroupedAirPatrols(
        StringBuilder sb,
        List<TerritoryAirPatrolDto> validPatrols,
        EmpireCompleteHumanView? view,
        PromptBudgetPolicy? policy = null)
    {
        var patrolUnitLabels = view != null ? EnginePanelInspector.BuildOwnPatrolUnitLabels(view) : null;
        var ownCoveredTerrs = new HashSet<int>();
        var ownInactive = view?.Meta != null && view.Meta.EmpireIndex >= 0
            ? AirPatrolCoverageHelper.BuildOwnExplicitlyInactiveUnitGuids(view, view.Meta.EmpireIndex)
            : null;
        var unitOrder = new List<ulong>();
        var unitTerrs = new Dictionary<ulong, List<int>>();
        var foreignVisible = new List<(int? TerrIdx, int ForeignCount, int? TotalCount)>();
        var foreignUnknownTerrs = new List<string>();
        var ownUnknownTerrs = new List<string>();

        foreach (var p in validPatrols)
        {
            int? terrIdx = p.TerritoryIndex;
            if (p.OwnPatrollingUnitGuids == null)
            {
                ownUnknownTerrs.Add(IntVal(p.TerritoryIndex));
            }
            else if (p.OwnPatrollingUnitGuids.Count > 0)
            {
                bool hasValidOwnUnit = false;
                var perTerrUnits = new HashSet<ulong>();
                foreach (ulong ug in p.OwnPatrollingUnitGuids)
                {
                    if (ug == 0UL || (ownInactive != null && ownInactive.Contains(ug)) || !perTerrUnits.Add(ug)) continue;
                    hasValidOwnUnit = true;
                    if (!unitTerrs.TryGetValue(ug, out var list))
                    {
                        list = new List<int>();
                        unitTerrs[ug] = list;
                        unitOrder.Add(ug);
                    }
                    if (terrIdx is int ti2 && !list.Contains(ti2)) list.Add(ti2);
                }
                if (hasValidOwnUnit && terrIdx is int ti && ti >= 0) ownCoveredTerrs.Add(ti);
            }

            if (p.ForeignPatrollingUnitCount is > 0)
                foreignVisible.Add((p.TerritoryIndex, p.ForeignPatrollingUnitCount.Value, p.PatrollingUnitCount));
            else if (p.ForeignPatrollingUnitCount == null)
                foreignUnknownTerrs.Add(IntVal(p.TerritoryIndex));
        }

        sb.AppendLine(AirPatrolsVerboseHeader);
        string foreignSummary = foreignVisible.Count > 0
            ? $"{foreignVisible.Count} with visible foreign patrols"
            : "0 visible foreign patrols";
        if (foreignUnknownTerrs.Count > 0)
            foreignSummary += $", {foreignUnknownTerrs.Count} foreign unknown (FoW)";

        var groups = new Dictionary<string, (string Descriptor, string TerrList, int TerrCount, List<int> Terrs, List<ulong> UnitIds)>(StringComparer.Ordinal);
        var groupOrder = new List<string>();
        foreach (ulong ug in unitOrder)
        {
            var terrs = unitTerrs[ug];
            terrs.Sort();
            string terrList = string.Join(", ", terrs.Select(t => t >= 0 ? t.ToString(CultureInfo.InvariantCulture) : "unknown"));
            string descriptor = string.Empty;
            if (patrolUnitLabels != null && patrolUnitLabels.TryGetValue(ug, out string? resolved))
            {
                string prefix = $"unitId={ug} ";
                descriptor = resolved.StartsWith(prefix, StringComparison.Ordinal) ? resolved[prefix.Length..] : resolved;
            }
            string key = $"{(descriptor.Length > 0 ? descriptor : "__RAW__")}\x1F{terrList}";
            if (!groups.TryGetValue(key, out var grp))
            {
                grp = (descriptor, terrList, terrs.Count, new List<int>(terrs), new List<ulong>());
                groups[key] = grp;
                groupOrder.Add(key);
            }
            grp.UnitIds.Add(ug);
        }

        int totalCapSlots = 0;
        var capHitsByTerr = new Dictionary<int, int>();
        foreach (string key in groupOrder)
        {
            var grp = groups[key];
            totalCapSlots += grp.TerrCount;
            foreach (int t in grp.Terrs)
            {
                if (t < 0) continue;
                capHitsByTerr[t] = capHitsByTerr.TryGetValue(t, out int cnt) ? cnt + 1 : 1;
            }
        }
        var overlappedTerrs = capHitsByTerr.Where(kv => kv.Value > 1).Select(kv => kv.Key).OrderBy(t => t).ToList();
        if (overlappedTerrs.Count > 0)
        {
            string overlapList = string.Join(", ", overlappedTerrs.Select(t => t.ToString(CultureInfo.InvariantCulture)));
            sb.AppendLine(
                $"  - **Coverage Summary**: {validPatrols.Count} unique patrolled territories ({totalCapSlots} squadron CAP slots; {overlappedTerrs.Count} overlapped: Terr#[{overlapList}]; {ownCoveredTerrs.Count} own-covered by {unitOrder.Count} own units, {foreignSummary})");
        }
        else
        {
            sb.AppendLine(
                $"  - **Coverage Summary**: {validPatrols.Count} patrolled territories ({ownCoveredTerrs.Count} own-covered by {unitOrder.Count} own units, {foreignSummary})");
        }

        foreach (string key in groupOrder)
        {
            var grp = groups[key];
            string terrWord = grp.TerrCount == 1 ? "terr" : "terrs";
            if (grp.Descriptor.Length > 0)
            {
                if (grp.UnitIds.Count == 1)
                    sb.AppendLine($"  - **Own CAP** unitId={grp.UnitIds[0]} {grp.Descriptor} -> {grp.TerrCount} {terrWord}: Terr#[{grp.TerrList}]");
                else
                    sb.AppendLine($"  - **Own CAP** {grp.UnitIds.Count}x {grp.Descriptor} (unitIds: {string.Join(", ", grp.UnitIds)}) -> {grp.TerrCount} {terrWord}: Terr#[{grp.TerrList}]");
            }
            else if (grp.UnitIds.Count == 1)
            {
                sb.AppendLine($"  - **Own CAP** unitId={grp.UnitIds[0]} -> {grp.TerrCount} {terrWord}: Terr#[{grp.TerrList}]");
            }
            else
            {
                sb.AppendLine($"  - **Own CAP** unitIds=[{string.Join(", ", grp.UnitIds)}] -> {grp.TerrCount} {terrWord}: Terr#[{grp.TerrList}]");
            }
        }

        if (foreignVisible.Count > 0)
        {
            sb.AppendLine(
                $"  - **Visible Foreign Patrols**: {string.Join(", ", foreignVisible.Select(f => $"Terr#{IntVal(f.TerrIdx)}(Foreign={f.ForeignCount}, Total={IntVal(f.TotalCount)})"))}");
        }
        if (foreignUnknownTerrs.Count > 0)
            sb.AppendLine($"  - **Foreign Patrol Count Unknown (FoW)**: Terr#[{string.Join(", ", foreignUnknownTerrs)}]");
        if (ownUnknownTerrs.Count > 0)
            sb.AppendLine($"  - **Own Patrol List Unknown**: Terr#[{string.Join(", ", ownUnknownTerrs)}]");

        AppendUncoveredPatrolTerritories(sb, view, validPatrols, ownCoveredTerrs, policy);
    }

    public static void AppendUncoveredPatrolTerritories(
        StringBuilder sb,
        EmpireCompleteHumanView? view,
        List<TerritoryAirPatrolDto> validPatrols,
        HashSet<int> ownCoveredTerrs,
        PromptBudgetPolicy? policy = null) =>
        AirPatrolCoverageHelper.AppendUncoveredPatrolTerritories(sb, view, validPatrols, ownCoveredTerrs, policy);

    private static void AppendStatusesGrouped(StringBuilder sb, List<EntityActiveStatusesDto>? rows, bool includeAllEntityIds, PromptBudgetPolicy? policy = null)
    {
        if (rows is not { Count: > 0 }) return;

        var groups = new Dictionary<string, (string Display, string Kind, List<ActiveStatusDto> SampleStatuses, List<EntityActiveStatusesDto> Rows)>(StringComparer.Ordinal);
        var groupOrder = new List<string>();
        foreach (var row in rows)
        {
            if (row?.Statuses == null || row.Statuses.Count == 0 || row.EntityGuid is not > 0UL) continue;
            var validSt = row.Statuses.Where(s => s != null).ToList();
            if (validSt.Count == 0) continue;

            if (validSt.All(s => IsGroupableStatusState(s.State)))
            {
                string kind = CleanToken(row.EntityKind);
                string key = LateTelemetryInlineSummaries.BuildActiveStatusGroupKey(kind, validSt);
                var dispParts = validSt.Select(st =>
                {
                    string lbl = FormatStatusLabel(st), dur = FormatStatusDuration(st), stName = LateTelemetryInlineSummaries.FormatActiveStatusState(st.State);
                    return stName.Length > 0 ? $"{lbl} ({dur}, State={stName})" : $"{lbl} ({dur})";
                });
                if (!groups.TryGetValue(key, out var grp))
                {
                    grp = (string.Join("; ", dispParts), kind, validSt, new List<EntityActiveStatusesDto>());
                    groups[key] = grp;
                    groupOrder.Add(key);
                }
                grp.Rows.Add(row);
            }
            else
            {
                AppendEntityStatusRow(sb, row);
            }
        }

        foreach (string key in groupOrder)
        {
            var grp = groups[key];
            int groupMin = policy?.IsHighCapacity == true ? int.MaxValue : 4;
            if (grp.Rows.Count < groupMin)
            {
                foreach (var r in grp.Rows) AppendEntityStatusRow(sb, r);
                continue;
            }
            if (includeAllEntityIds)
            {
                int minTurn = int.MaxValue;
                int maxTurn = int.MinValue;
                foreach (var r in grp.Rows)
                {
                    foreach (var st in r.Statuses!)
                    {
                        if (st == null) continue;
                        if (st.TurnWhenApplied < minTurn) minTurn = st.TurnWhenApplied;
                        if (st.TurnWhenApplied > maxTurn) maxTurn = st.TurnWhenApplied;
                    }
                }
                string appliedNote = minTurn <= maxTurn
                    ? (minTurn == maxTurn ? $", Applied=T{minTurn}" : $", Applied=T{minTurn}..T{maxTurn}")
                    : string.Empty;
                string allEntities = string.Join(", ", grp.Rows.Select(r =>
                    $"{grp.Kind} `{r.EntityGuid!.Value.ToString(CultureInfo.InvariantCulture)}`"));
                sb.AppendLine(
                    $"- **Active Statuses (Grouped)** — {grp.Display}{appliedNote}{LateTelemetryInlineSummaries.FormatActiveStatusDefinitionTag(grp.SampleStatuses)} ({grp.Rows.Count} {PluralizeEntityKind(grp.Kind)}): {allEntities}");
            }
            else
            {
                sb.AppendLine(LateTelemetryInlineSummaries.FormatGroupedActiveStatusLine(
                    grp.SampleStatuses,
                    grp.Rows.Count,
                    PluralizeEntityKind(grp.Kind),
                    grp.Rows.Select(r => r.EntityGuid!.Value)));
            }
        }
    }

    private static void AppendCompactStatuses(StringBuilder sb, List<EntityActiveStatusesDto>? rows, PromptBudgetPolicy? policy = null) =>
        AppendStatusesGrouped(sb, rows, includeAllEntityIds: false, policy);

    private static void AppendGroupedFullStatuses(StringBuilder sb, List<EntityActiveStatusesDto>? rows) =>
        AppendStatusesGrouped(sb, rows, includeAllEntityIds: true);

    private static bool IsDamagedOrFlaggedDistrict(DistrictCombatDetailDto d)
    {
        if (d.FortificationHealthRatioExact is > 0m and < 1m)
            return true;
        string rawStatus = d.DistrictStatus?.Trim() ?? string.Empty;
        if (rawStatus.Length > 0 &&
            !string.Equals(rawStatus, "Normal", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(rawStatus, "None", StringComparison.OrdinalIgnoreCase))
            return true;
        string rawInactive = d.InactiveFlags?.Trim() ?? string.Empty;
        return rawInactive.Length > 0 && !string.Equals(rawInactive, "None", StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatDistrictStatVector(DistrictCombatDetailDto d, bool omitDefaultFlags = false)
    {
        var parts = new List<string>(8)
        {
            $"FortHP=`{Num(d.FortificationHealthRatioExact)}`",
            $"FortBonus=`{Num(d.FortificationBonusExact)}`",
            $"AntiAir=`{Num(d.AntiAirCombatStrengthExact)}`",
            $"BombardMult=`{Num(d.BombardmentDamageMultiplierExact)}`"
        };
        if (!omitDefaultFlags || d.HasTrainStation != false)
            parts.Add($"Rail=`{BoolVal(d.HasTrainStation)}`");
        if (!omitDefaultFlags || d.AllowsShipping != false)
            parts.Add($"Shipping=`{BoolVal(d.AllowsShipping)}`");
        if (!omitDefaultFlags || d.IsHolySite != false)
            parts.Add($"HolySite=`{BoolVal(d.IsHolySite)}`");
        if (d.FortificationHealthRegenExact.HasValue)
            parts.Add($"FortRegen=`{Num(d.FortificationHealthRegenExact)}`");
        return string.Join(", ", parts);
    }

    private static string ExtractShortDistrictDefinitionToken(string? definitionName)
    {
        if (string.IsNullOrWhiteSpace(definitionName)) return string.Empty;
        string trimmed = definitionName.Trim();
        string[] parts = trimmed.Split('_', StringSplitOptions.RemoveEmptyEntries);
        for (int i = parts.Length - 1; i >= 0; i--)
        {
            string seg = parts[i].Trim();
            if (seg.Length == 0) continue;
            bool allDigits = true;
            for (int j = 0; j < seg.Length; j++)
            {
                if (!char.IsDigit(seg[j])) { allDigits = false; break; }
            }
            if (!allDigits) return seg;
        }
        return trimmed;
    }

    private static string FormatShortDistrictName(DistrictCompleteState d)
    {
        string? title = OfficialEnglishLocalization.ResolveOfficialTitle(d.DefinitionName, d.LocalizedName);
        string defTail = ExtractShortDistrictDefinitionToken(d.DefinitionName);
        string candidate;
        if (!string.IsNullOrWhiteSpace(title))
        {
            string cleanTitle = CleanToken(title);
            if (cleanTitle == "unknown") cleanTitle = string.Empty;
            candidate = cleanTitle.Length > 24 && defTail.Length > 0 && defTail.Length < cleanTitle.Length
                ? CleanToken(defTail)
                : cleanTitle;
        }
        else
        {
            candidate = defTail.Length > 0 ? CleanToken(defTail) : string.Empty;
        }
        return candidate == "unknown" ? string.Empty : candidate;
    }

    private static Dictionary<ulong, string> BuildOwnDistrictShortNames(EmpireCompleteHumanView? view)
    {
        var map = new Dictionary<ulong, string>();
        if (view?.Settlements == null) return map;
        foreach (var s in view.Settlements)
        {
            if (s?.Districts == null) continue;
            foreach (var d in s.Districts)
            {
                if (d == null || d.DistrictGuid == 0UL || map.ContainsKey(d.DistrictGuid)) continue;
                string shortName = FormatShortDistrictName(d);
                if (shortName.Length > 0)
                    map[d.DistrictGuid] = shortName;
            }
        }
        return map;
    }

    private static void AppendCompactOwnDistrictGroup(
        StringBuilder sb,
        ulong settlementGuid,
        List<DistrictCombatDetailDto> districts,
        string? cityTag,
        Dictionary<ulong, string>? districtNames = null,
        bool omitDefaultFlags = false,
        PromptBudgetPolicy? policy = null)
    {
        if (districts.Count == 0) return;
        string tag = settlementGuid == 0 ? "settlement unavailable" :
            string.IsNullOrEmpty(cityTag) ? $"`settlementId={settlementGuid}`" : cityTag;

        var outliers = new List<DistrictCombatDetailDto>();
        var buckets = new Dictionary<string, List<DistrictCombatDetailDto>>(StringComparer.Ordinal);
        foreach (var d in districts)
        {
            if (IsDamagedOrFlaggedDistrict(d))
            {
                outliers.Add(d);
                continue;
            }
            string vec = FormatDistrictStatVector(d, omitDefaultFlags);
            if (!buckets.TryGetValue(vec, out var list))
            {
                list = new List<DistrictCombatDetailDto>();
                buckets[vec] = list;
            }
            list.Add(d);
        }

        if (buckets.Count > 0)
        {
            int maxLabelsPerGroup = policy?.IsHighCapacity == true ? int.MaxValue : LegacyMaxDistrictLabelsPerGroup;
            var ordered = buckets
                .OrderByDescending(kv => kv.Value.Count)
                .ThenBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv =>
                {
                    var items = kv.Value;
                    var labels = new List<string>(Math.Min(items.Count, maxLabelsPerGroup));
                    if (districtNames is { Count: > 0 })
                    {
                        foreach (var item in items)
                        {
                            if (item.DistrictGuid is ulong dg && dg > 0UL &&
                                districtNames.TryGetValue(dg, out string? shortName) && shortName.Length > 0)
                            {
                                labels.Add($"{shortName}({dg.ToString(CultureInfo.InvariantCulture)})");
                                if (labels.Count >= maxLabelsPerGroup) break;
                            }
                        }
                    }
                    if (labels.Count == 0)
                        return $"{items.Count}x ({kv.Key})";
                    int extraCount = items.Count - labels.Count;
                    string morePart = extraCount > 0 ? $", +{extraCount} more" : string.Empty;
                    return $"{items.Count}x [{string.Join(", ", labels)}{morePart}] ({kv.Key})";
                });
            string outlierNote = outliers.Count > 0
                ? $" | {outliers.Count} damaged/flagged outlier{(outliers.Count == 1 ? "" : "s")} below"
                : string.Empty;
            sb.AppendLine(
                $"- **District Fortification** ({tag}, {districts.Count} fortified/special): {string.Join("; ", ordered)}{outlierNote}");
        }
        else
        {
            sb.AppendLine(
                $"- **District Fortification** ({tag}, {districts.Count} fortified/special — all damaged/flagged):");
        }

        foreach (var d in outliers)
        {
            var extra = new StringBuilder();
            string rawStatus = d.DistrictStatus?.Trim() ?? string.Empty;
            if (rawStatus.Length > 0 &&
                !string.Equals(rawStatus, "Normal", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(rawStatus, "None", StringComparison.OrdinalIgnoreCase))
                extra.Append($", Status=`{CleanToken(rawStatus)}`");
            string rawInactive = d.InactiveFlags?.Trim() ?? string.Empty;
            if (rawInactive.Length > 0 && !string.Equals(rawInactive, "None", StringComparison.OrdinalIgnoreCase))
                extra.Append($", Inactive=`{CleanToken(rawInactive)}`");
            string namePart = d.DistrictGuid is ulong odg && odg > 0UL &&
                              districtNames != null &&
                              districtNames.TryGetValue(odg, out string? outlierName) && outlierName.Length > 0
                ? $" [{outlierName}]"
                : string.Empty;
            sb.AppendLine(
                $"  - Outlier District `{UlongVal(d.DistrictGuid)}` @ tile=`{IntVal(d.TileIndex)}`{namePart}: {FormatDistrictStatVector(d, omitDefaultFlags)}{extra}");
        }
    }

    public static void AppendCompactLateWarDetails(StringBuilder sb, EmpireCompleteHumanView? view, LateWarTelemetryDto? data) =>
        AppendCompactLateWarDetails(sb, view, data, policy: null);

    public static void AppendCompactLateWarDetails(StringBuilder sb, EmpireCompleteHumanView? view, LateWarTelemetryDto? data, PromptBudgetPolicy? policy)
    {
        if (sb == null || data == null) return;
        bool omitDefaultFlags = view != null && ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20);
        var cityTags = BuildCityTags(view);
        var armyTags = BuildArmyTags(view);
        var ownArmies = BuildOwnArmiesById(view);
        var unitHealth = BuildUnitHealthRatios(view);
        var districtNames = BuildOwnDistrictShortNames(view);

        // 0. Compact >= 6 territory air patrol table into 1-2 lines pointing to targetId="patrols".
        CompactAirPatrolBlockIfNeeded(sb, data, policy);

        // 1. Active statuses: group ANY identical signature (StatusName, RemainingTurns, Duration, State) with count >= 4.
        AppendCompactStatuses(sb, data.OwnArmyStatuses, policy);

        // 2. Army stealth & unit attrition (O(N) indexed).
        var stealthList = (data.OwnArmyStealthDetails ?? new List<ArmyStealthDetailDto>()).Where(a => a?.ArmyGuid is > 0UL).ToList();
        var unitList = (data.OwnUnitAttritionDetails ?? new List<UnitAttritionDetailDto>()).Where(u => u != null).ToList();
        var stealthByArmy = stealthList.GroupBy(a => a.ArmyGuid!.Value).ToDictionary(g => g.Key, g => g.First());
        var unitsByArmy = unitList.Where(u => u.OwnerCollectionGuid is > 0UL).GroupBy(u => u.OwnerCollectionGuid!.Value).ToDictionary(g => g.Key, g => g.ToList());
        var allArmyIds = stealthByArmy.Keys.Concat(unitsByArmy.Keys.Where(k => k > 0UL)).Distinct().ToList();

        if (policy?.IsHighCapacity == true || (stealthList.Count <= 3 && unitList.Count <= 3))
        {
            string? commonHeal = AppendCommonHealResourcesLegend(sb, unitList);
            foreach (ulong id in allArmyIds)
            {
                var oa = ownArmies.GetValueOrDefault(id);
                if (stealthByArmy.TryGetValue(id, out var st)) AppendArmyStealthRow(sb, st, armyTags.GetValueOrDefault(id), oa, omitDefaultFlags);
                else if (HasDepletedOrReplenishingOwnStealth(oa)) AppendOwnArmyDepletedStealthFallbackRow(sb, oa!, armyTags.GetValueOrDefault(id));
                if (unitsByArmy.TryGetValue(id, out var ul)) foreach (var u in ul) AppendUnitAttritionRow(sb, u, commonHeal, omitDefaultFlags);
            }
            foreach (var oa in ownArmies.Values)
                if (!stealthByArmy.ContainsKey(oa.ArmyGuid) && !unitsByArmy.ContainsKey(oa.ArmyGuid) && HasDepletedOrReplenishingOwnStealth(oa))
                    AppendOwnArmyDepletedStealthFallbackRow(sb, oa, armyTags.GetValueOrDefault(oa.ArmyGuid));
            if (unitsByArmy.TryGetValue(0UL, out var smallOrphans)) foreach (var u in smallOrphans) AppendUnitAttritionRow(sb, u, commonHeal, omitDefaultFlags);
        }
        else
        {
            bool highlightNonZeroDisband = ShouldHighlightNonZeroDisband(unitList, unitHealth);
            int baseArmies = 0, baseUnits = 0, baseStealthUnits = 0, baseZeroDisbandUnits = 0;
            var armyRenderPlan = new List<(ulong ArmyId, ArmyStealthDetailDto? Stealth, ArmyCompleteState? OwnArmy, bool ActiveArmy, List<UnitAttritionDetailDto>? ActiveUnits)>();
            var activeOrphans = new List<UnitAttritionDetailDto>();
            var allDisplayedUnits = new List<UnitAttritionDetailDto>();

            foreach (ulong id in allArmyIds)
            {
                stealthByArmy.TryGetValue(id, out var st);
                var oa = ownArmies.GetValueOrDefault(id);
                bool activeArmy = st != null
                    ? IsCompactActiveStealth(st, oa)
                    : HasDepletedOrReplenishingOwnStealth(oa);
                if (st != null && !activeArmy) baseArmies++;
                unitsByArmy.TryGetValue(id, out var ul);
                List<UnitAttritionDetailDto>? activeUnits = null;
                if (ul != null)
                {
                    foreach (var u in ul)
                    {
                        if (IsCompactNoteworthyUnit(u, unitHealth, highlightNonZeroDisband))
                        {
                            activeUnits ??= new List<UnitAttritionDetailDto>();
                            activeUnits.Add(u);
                            allDisplayedUnits.Add(u);
                        }
                        else
                        {
                            baseUnits++;
                            if (u.IsStealthForBattle == true) baseStealthUnits++;
                            if (u.MoneyOnDisbandExact == 0m) baseZeroDisbandUnits++;
                        }
                    }
                }
                if (activeArmy || activeUnits is { Count: > 0 })
                    armyRenderPlan.Add((id, st, oa, activeArmy, activeUnits));
            }
            foreach (var oa in ownArmies.Values)
            {
                if (!stealthByArmy.ContainsKey(oa.ArmyGuid) && !unitsByArmy.ContainsKey(oa.ArmyGuid) &&
                    HasDepletedOrReplenishingOwnStealth(oa))
                    armyRenderPlan.Add((oa.ArmyGuid, null, oa, true, null));
            }
            if (unitsByArmy.TryGetValue(0UL, out var orphans))
            {
                foreach (var u in orphans)
                {
                    if (IsCompactNoteworthyUnit(u, unitHealth, highlightNonZeroDisband))
                    {
                        activeOrphans.Add(u);
                        allDisplayedUnits.Add(u);
                    }
                    else
                    {
                        baseUnits++;
                        if (u.IsStealthForBattle == true) baseStealthUnits++;
                        if (u.MoneyOnDisbandExact == 0m) baseZeroDisbandUnits++;
                    }
                }
            }

            string? commonHeal = AppendCommonHealResourcesLegend(sb, allDisplayedUnits);
            foreach (var entry in armyRenderPlan)
            {
                string tag = armyTags.GetValueOrDefault(entry.ArmyId) ?? $"`armyId={entry.ArmyId}`";
                if (entry.ActiveArmy && entry.Stealth != null) AppendArmyStealthRow(sb, entry.Stealth, tag, entry.OwnArmy, omitDefaultFlags);
                else if (entry.ActiveArmy && entry.OwnArmy != null) AppendOwnArmyDepletedStealthFallbackRow(sb, entry.OwnArmy, tag);
                else sb.AppendLine($"- **Army Unit Attrition** ({tag}):");
                if (entry.ActiveUnits != null) foreach (var u in entry.ActiveUnits) AppendUnitAttritionRow(sb, u, commonHeal, omitDefaultFlags);
            }
            foreach (var u in activeOrphans) AppendUnitAttritionRow(sb, u, commonHeal, omitDefaultFlags);

            if (baseArmies > 0)
                sb.AppendLine($"- **Army Stealth (Baseline)**: {baseArmies} armies without highlighted activity — full list via `targetId=\"late_war:stealth\"` or `targetId=\"late_war:army:<armyId>\"`");
            if (baseUnits > 0)
            {
                string stealthNote = baseStealthUnits > 0 ? $"incl. {baseStealthUnits} StealthForBattle=true; " : string.Empty;
                string disbandNote = baseZeroDisbandUnits == baseUnits ? ", DisbandMoney=0" : string.Empty;
                string stealthFlag = baseStealthUnits == 0 ? ", StealthForBattle=false" : string.Empty;
                sb.AppendLine($"- **Unit Attrition (Baseline)**: {baseUnits} undamaged zero-attrition units ({stealthNote}TrespassDmg=0, LostAtSeaDmg=0, SpyHuntDmg=0{disbandNote}{stealthFlag}) — full list via `targetId=\"late_war:attrition\"` or `targetId=\"late_war:army:<armyId>\"`");
            }
        }

        // 3. Settlement surveillance & district combat (O(N) indexed).
        var survList = (data.OwnSettlementSurveillance ?? new List<SettlementSurveillanceDto>()).Where(s => s?.SettlementGuid is > 0UL).ToList();
        var distList = DisplayDistricts(view,data);
        var distByCity = distList.GroupBy(d => d.SettlementGuid is ulong sg && sg > 0UL ? sg : 0UL).ToDictionary(g => g.Key, g => g.ToList());
        if (policy?.IsHighCapacity == true || survList.Count <= 3)
            foreach (var s in survList) AppendSettlementSurveillanceRow(sb, s, cityTags.GetValueOrDefault(s.SettlementGuid!.Value));
        else
        {
            int quietSurv = 0;
            foreach (var s in survList)
                if (IsActiveSurveillance(s)) AppendSettlementSurveillanceRow(sb, s, cityTags.GetValueOrDefault(s.SettlementGuid!.Value)); else quietSurv++;
            if (quietSurv > 0)
                sb.AppendLine($"- **Settlement Surveillance (Quiet)**: {quietSurv} settlements without confirmed alerts — full modifiers via `targetId=\"late_war:fortifications\"` or `targetId=\"late_war:city:<cityId>\"`");
        }
        if (distList.Count <= 3)
            foreach (var kv in distByCity) AppendDistrictCombatGroup(sb, kv.Key, kv.Value, cityTags.GetValueOrDefault(kv.Key), omitDefaultFlags);
        else
        {
            int baseDistricts = 0;
            bool anyCompactedOwnCity = false;
            var foreignSpecial = new Dictionary<ulong, List<DistrictCombatDetailDto>>();
            foreach (var kv in distByCity)
            {
                var special = kv.Value.Where(IsNoteworthyDistrict).ToList();
                baseDistricts += kv.Value.Count - special.Count;
                var ownSpec = special.Where(d => d.IsOwnedByViewer != false).ToList();
                var forSpec = special.Where(d => d.IsOwnedByViewer == false).ToList();
                if (ownSpec.Count == 1)
                {
                    AppendDistrictCombatGroup(sb, kv.Key, ownSpec, cityTags.GetValueOrDefault(kv.Key), omitDefaultFlags);
                }
                else if (ownSpec.Count > 1)
                {
                    AppendCompactOwnDistrictGroup(sb, kv.Key, ownSpec, cityTags.GetValueOrDefault(kv.Key), districtNames, omitDefaultFlags, policy);
                    anyCompactedOwnCity = true;
                }
                if (forSpec.Count > 0) foreignSpecial[kv.Key] = forSpec;
            }
            if (anyCompactedOwnCity)
            {
                sb.AppendLine(
                    "- *Fortification Note*: `AntiAir` = DistrictAntiAir (district-only; total territory AA incl. patrolling units via " +
                    "`view_panel(tab=\"military\", targetId=\"anti_air:<terrIdx>\")`); full per-district table via " +
                    "`targetId=\"late_war:fortifications\"` or `targetId=\"late_war:city:<cityId>\"`.");
            }
            int foreignCount = foreignSpecial.Values.Sum(v => v.Count);
            if (policy?.IsHighCapacity != true && foreignCount >= 6)
                sb.AppendLine($"- **Foreign fortified/special districts ({foreignCount} across {foreignSpecial.Keys.Count(id => id != 0)} cities{(foreignSpecial.ContainsKey(0) ? " plus unidentified settlements" : "")})**: {string.Join(", ", foreignSpecial.OrderByDescending(kv => kv.Value.Count).ThenBy(kv => kv.Key).Select(kv => kv.Key > 0UL ? $"cityId={kv.Key} ({kv.Value.Count})" : $"settlement unavailable ({kv.Value.Count})"))} — full list via `targetId=\"late_war:fortifications\"` or `targetId=\"late_war:city:<cityId>\"`");
            else foreach (var kv in foreignSpecial) AppendDistrictCombatGroup(sb, kv.Key, kv.Value, cityTags.GetValueOrDefault(kv.Key), omitDefaultFlags);
            if (baseDistricts > 0)
                sb.AppendLine($"- **Other districts**: {baseDistricts} rows without highlighted readings — full list via `targetId=\"late_war:fortifications\"` or `targetId=\"late_war:city:<cityId>\"`");
        }
        if (omitDefaultFlags && (stealthList.Count > 0 || unitList.Count > 0 || distList.Count > 0))
            sb.AppendLine("- *Compact Default Legend*: omitted boolean flags (`WatchingCity`/`Decoy`/`TrespassFatal`/`SpyHuntFatal`/`StealthForBattle`/`Rail`/`Shipping`/`HolySite`) = `false`; omitted attrition/disband values (`TrespassDmg`/`LostAtSeaDmg`/`SpyHuntDmg`/`SpyHuntDmgRatio`/`DisbandMoney`) = `0` (`unknown` is shown explicitly).");
    }

    public static void AppendFullLateWarSubView(StringBuilder sb, EmpireCompleteHumanView? view, LateWarTelemetryDto? data, string subView, ulong entityGuid = 0UL)
    {
        if (sb == null || data == null) return;
        int before = sb.Length;
        switch (subView)
        {
            case "statuses":
                AppendGroupedFullStatuses(sb, data.OwnArmyStatuses);
                if (sb.Length == before) sb.AppendLine("- No active statuses observed.");
                break;
            case "stealth":
            {
                var armyTags = BuildArmyTags(view);
                var ownArmies = BuildOwnArmiesById(view);
                var seen = new HashSet<ulong>();
                foreach (var a in data.OwnArmyStealthDetails ?? Enumerable.Empty<ArmyStealthDetailDto>())
                {
                    if (a?.ArmyGuid is ulong ag && ag > 0UL)
                    {
                        seen.Add(ag);
                        AppendArmyStealthRow(sb, a, armyTags.GetValueOrDefault(ag), ownArmies.GetValueOrDefault(ag));
                    }
                }
                foreach (var oa in ownArmies.Values)
                    if (!seen.Contains(oa.ArmyGuid) && HasDepletedOrReplenishingOwnStealth(oa))
                        AppendOwnArmyDepletedStealthFallbackRow(sb, oa, armyTags.GetValueOrDefault(oa.ArmyGuid));
                if (sb.Length == before) sb.AppendLine("- No army stealth details observed.");
                break;
            }
            case "attrition":
            {
                var armyTags = BuildArmyTags(view);
                var validUnits = (data.OwnUnitAttritionDetails ?? Enumerable.Empty<UnitAttritionDetailDto>()).Where(u => u != null).ToList();
                string? commonHeal = AppendCommonHealResourcesLegend(sb, validUnits);
                foreach (var grp in validUnits.GroupBy(u => u.OwnerCollectionGuid is ulong uog && uog > 0UL ? uog : 0UL))
                {
                    string tag = grp.Key > 0UL ? (armyTags.GetValueOrDefault(grp.Key) ?? $"`armyId={grp.Key}`") : "Unassigned";
                    sb.AppendLine($"- **Unit Attrition** ({tag}, {grp.Count()} units):");
                    foreach (var u in grp) AppendUnitAttritionRow(sb, u, commonHeal);
                }
                if (sb.Length == before) sb.AppendLine("- No unit attrition details observed.");
                break;
            }
            case "fortifications":
            {
                var cityTags = BuildCityTags(view);
                var survByCity = (data.OwnSettlementSurveillance ?? Enumerable.Empty<SettlementSurveillanceDto>()).Where(s => s?.SettlementGuid is > 0UL).GroupBy(s => s.SettlementGuid!.Value).ToDictionary(g => g.Key, g => g.First());
                var distByCity = DisplayDistricts(view,data).GroupBy(d => d.SettlementGuid is ulong sg && sg > 0UL ? sg : 0UL).ToDictionary(g => g.Key, g => g.ToList());
                foreach (ulong sg in survByCity.Keys.Concat(distByCity.Keys).Distinct())
                {
                    string? tag = cityTags.GetValueOrDefault(sg);
                    if (survByCity.TryGetValue(sg, out var s)) AppendSettlementSurveillanceRow(sb, s, tag);
                    if (distByCity.TryGetValue(sg, out var dl)) AppendDistrictCombatGroup(sb, sg, dl, tag);
                }
                if (sb.Length == before) sb.AppendLine("- No settlement surveillance or district fortification telemetry observed.");
                break;
            }
            case "city":
            {
                string? tag = BuildCityTags(view).GetValueOrDefault(entityGuid);
                var surv = data.OwnSettlementSurveillance?.FirstOrDefault(s => s != null && s.SettlementGuid == entityGuid);
                if (surv != null) AppendSettlementSurveillanceRow(sb, surv, tag);
                var dists = DisplayDistricts(view,data).Where(d=>d.SettlementGuid==entityGuid).ToList();
                if (dists is { Count: > 0 })
                {
                    AppendDistrictCombatGroup(sb, entityGuid, dists, tag);
                    var dIds = new HashSet<ulong>(dists.Where(d => d.DistrictGuid is > 0UL).Select(d => d.DistrictGuid!.Value));
                    foreach (var st in data.OwnArmyStatuses ?? Enumerable.Empty<EntityActiveStatusesDto>())
                        if (st?.EntityGuid is ulong eg && dIds.Contains(eg)) AppendEntityStatusRow(sb, st);
                }
                if (sb.Length == before) sb.AppendLine($"- No surveillance or fortification telemetry recorded for `settlementId={entityGuid}`.");
                break;
            }
            case "army":
            {
                string? tag = BuildArmyTags(view).GetValueOrDefault(entityGuid);
                var ownArmy = BuildOwnArmiesById(view).GetValueOrDefault(entityGuid);
                var stealth = data.OwnArmyStealthDetails?.FirstOrDefault(a => a != null && a.ArmyGuid == entityGuid);
                if (stealth != null) AppendArmyStealthRow(sb, stealth, tag, ownArmy);
                else if (HasDepletedOrReplenishingOwnStealth(ownArmy)) AppendOwnArmyDepletedStealthFallbackRow(sb, ownArmy!, tag);
                var units = data.OwnUnitAttritionDetails?.Where(u => u != null && u.OwnerCollectionGuid == entityGuid).ToList();
                if (units is { Count: > 0 })
                {
                    string? commonHeal = AppendCommonHealResourcesLegend(sb, units);
                    foreach (var u in units) AppendUnitAttritionRow(sb, u, commonHeal);
                }
                var ids = new HashSet<ulong> { entityGuid };
                if (units != null) foreach (var u in units) if (u.UnitGuid is ulong ug && ug > 0UL) ids.Add(ug);
                var army = view?.Military?.OwnArmies?.FirstOrDefault(a => a != null && a.ArmyGuid == entityGuid);
                if (army?.Units != null) foreach (var u in army.Units) if (u?.UnitGuid is ulong ug && ug > 0UL) ids.Add(ug);
                foreach (var st in data.OwnArmyStatuses ?? Enumerable.Empty<EntityActiveStatusesDto>())
                    if (st?.EntityGuid is ulong eg && ids.Contains(eg)) AppendEntityStatusRow(sb, st);
                if (sb.Length == before) sb.AppendLine($"- No status, stealth, or attrition telemetry recorded for `armyId={entityGuid}`.");
                break;
            }
        }
    }
}
