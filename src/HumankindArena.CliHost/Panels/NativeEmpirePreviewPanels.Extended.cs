using System.Globalization;
using System.Text;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

public static partial class NativeEmpirePreviewPanels
{
    private static string EntityLabel(EmpireCompleteHumanView? view, ulong entityGuid)
    {
        if (view?.Meta != null && view.Meta.EmpireGuid != 0UL && view.Meta.EmpireGuid == entityGuid)
            return $"{EmpireTag(view, view.Meta.EmpireIndex)} (`entityGuid={entityGuid}`)";

        var city = view?.Settlements?.FirstOrDefault(s => s != null && s.SettlementGuid == entityGuid);
        if (city != null)
            return CityLabel(view, entityGuid);

        var army = view?.Military?.OwnArmies?.FirstOrDefault(a => a != null && a.ArmyGuid == entityGuid);
        if (army != null)
            return $"{MapIdentity.Name(army.Name, $"Army_{entityGuid}")} (`armyId={entityGuid}`)";

        var sq = view?.Military?.OwnSquadrons?.FirstOrDefault(s => s != null && s.SquadronGuid == entityGuid);
        if (sq != null)
            return $"{MapIdentity.Name(sq.Name, $"Squadron_{entityGuid}")} (`squadronId={entityGuid}`)";

        var unit = FindOwnUnit(view, entityGuid);
        if (unit != null && !string.IsNullOrWhiteSpace(unit.DefinitionName))
            return $"`{CleanInline(unit.DefinitionName)}` (`unitId={entityGuid}`)";

        return $"`entityGuid={entityGuid}`";
    }

    private static UnitCompleteState? FindOwnUnit(EmpireCompleteHumanView? view, ulong unitGuid)
    {
        if (view?.Military == null || unitGuid == 0UL) return null;
        if (view.Military.OwnArmies != null)
        {
            foreach (var army in view.Military.OwnArmies)
            {
                var found = army?.Units?.FirstOrDefault(u => u != null && u.UnitGuid == unitGuid);
                if (found != null) return found;
            }
        }
        if (view.Military.OwnSquadrons != null)
        {
            foreach (var sq in view.Military.OwnSquadrons)
            {
                var found = sq?.Units?.FirstOrDefault(u => u != null && u.UnitGuid == unitGuid);
                if (found != null) return found;
            }
        }
        return null;
    }

    private static string UnitLabel(EmpireCompleteHumanView? view, ulong unitGuid)
    {
        var unit = FindOwnUnit(view, unitGuid);
        if (unit != null && !string.IsNullOrWhiteSpace(unit.DefinitionName))
            return $"`{CleanInline(unit.DefinitionName)}` (`unitId={unitGuid}`)";
        return $"`unitId={unitGuid}`";
    }

    private static string CoordsTag(int? col, int? row, int tileIndex) =>
        col.HasValue && row.HasValue
            ? $"`({col.Value.ToString(CultureInfo.InvariantCulture)},{row.Value.ToString(CultureInfo.InvariantCulture)})` (TileIndex=`{tileIndex}`)"
            : $"TileIndex=`{tileIndex}`";

    private static string FormatExtended(EmpireCompleteHumanView view, NativeEmpireQueryResponse resp)
    {
        string? kind = resp.Selection?.Kind;
        return kind switch
        {
            EmpirePreviewChecks.PropertyBreakdownKind when resp.PropertyBreakdown != null =>
                FormatPropertyBreakdown(view, resp, resp.PropertyBreakdown),
            EmpirePreviewChecks.DistrictFailuresKind when resp.DistrictFailures != null =>
                FormatDistrictFailures(view, resp, resp.DistrictFailures),
            EmpirePreviewChecks.FortificationBreakdownKind when resp.FortificationBreakdown != null =>
                FormatFortificationBreakdown(view, resp, resp.FortificationBreakdown),
            EmpirePreviewChecks.DepositExtractionKind when resp.DepositExtraction != null =>
                FormatDepositExtraction(view, resp, resp.DepositExtraction),
            EmpirePreviewChecks.TradeRoadsKind when resp.TradeRoads != null =>
                FormatTradeRoads(view, resp, resp.TradeRoads),
            EmpirePreviewChecks.MinorTendencyKind when resp.MinorTendency != null =>
                FormatMinorTendency(view, resp, resp.MinorTendency),
            EmpirePreviewChecks.MinorTreatyEffectsKind when resp.MinorTreatyEffects != null =>
                FormatMinorTreatyEffects(view, resp, resp.MinorTreatyEffects),
            EmpirePreviewChecks.UnitPropertiesKind when resp.UnitProperties != null =>
                FormatUnitProperties(view, resp, resp.UnitProperties),
            EmpirePreviewChecks.UnitVeterancyKind when resp.UnitVeterancy != null =>
                FormatUnitVeterancy(view, resp, resp.UnitVeterancy),
            EmpirePreviewChecks.StatusEffectsKind when resp.StatusEffects != null =>
                FormatStatusEffects(view, resp, resp.StatusEffects),
            EmpirePreviewChecks.DistrictPropertiesKind when resp.DistrictProperties != null =>
                FormatDistrictProperties(view, resp, resp.DistrictProperties),
            _ => "ERROR [EmpirePreviewUnavailable]: Unrecognized or empty native empire preview payload."
        };
    }

    private static string FormatPropertyBreakdown(
        EmpireCompleteHumanView view, NativeEmpireQueryResponse resp, PropertyBreakdownPreviewDto p)
    {
        if (!resp.Succeeded &&
            string.Equals(resp.RequestStatus, EmpirePreviewChecks.UnknownPropertyNameStatus, StringComparison.Ordinal))
        {
            if (PlayerPropertyCatalog.Current(view))
            {
                var catalog = PlayerPropertyCatalog.Read(view, p.EntityGuid);
                if (!catalog.Owned || !catalog.Safe(p, false))
                    return "ERROR [EmpirePreviewUnavailable]: Property list could not be verified.";
                string prefix = catalog.Empire ? "prop:" : p.EntityGuid.ToString(CultureInfo.InvariantCulture) + ":prop:";
                var publicNames = catalog.Options().Select(n => "- `" + prefix + n + "`");
                string help = catalog.Empire ? " Use view_panel(tab=\"economy\") for revealed resources and imports." : "";
                return $"ERROR [{EmpirePreviewChecks.UnknownPropertyNameStatus}]: No unique displayed property matched this selection.{help}\n" +
                    $"Visible selections for this seat at T{TurnVal(view)}, frame {FrameVal(resp)}\n" +
                    string.Join("\n", publicNames);
            }
            var err = new StringBuilder(1024);
            err.AppendLine(
                $"ERROR [{EmpirePreviewChecks.UnknownPropertyNameStatus}]: Property `{TextVal(p.PropertyName)}` does not exist on {EntityLabel(view, p.EntityGuid)} (Turn {TurnVal(view)}, Frame {FrameVal(resp)}).");
            var avail = p.AvailablePropertyNames?
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(CleanInline)
                .ToList() ?? new List<string>();
            if (avail.Count > 0)
            {
                string? topTitle = !string.IsNullOrWhiteSpace(p.TopMatchedDisplayTitle)
                    ? LateTelemetryInlineSummaries.CleanNativeMarkup(p.TopMatchedDisplayTitle)
                    : null;
                if (!string.IsNullOrEmpty(topTitle))
                    err.AppendLine($"Best display-title match: `{avail[0]}` (game UI title: `{topTitle}`).");
                err.AppendLine($"Live valid properties on this entity ({avail.Count} shown; top entries ranked by live game display-title/name match): {string.Join(", ", avail.Select(n => $"`{n}`"))}");
                err.AppendLine("Retry with one of the exact native property names listed above. Read-only diagnostic. No order sent.");
            }
            else
            {
                err.AppendLine("No live properties were reported on this entity. Read-only diagnostic. No order sent.");
            }
            return err.ToString();
        }

        var sb = new StringBuilder(1024);
        string subPart = string.IsNullOrWhiteSpace(p.SubPropertyName)
            ? string.Empty
            : $" / SubProperty=`{CleanInline(p.SubPropertyName)}`";
        string? requestedProp = resp.Selection?.PropertyName?.Trim();
        string resolvedNote = resp.Succeeded &&
                              !string.IsNullOrWhiteSpace(requestedProp) &&
                              !string.IsNullOrWhiteSpace(p.PropertyName) &&
                              !string.Equals(requestedProp, p.PropertyName.Trim(), StringComparison.OrdinalIgnoreCase)
            ? $" (resolved from UI title '{CleanInline(requestedProp)}')"
            : string.Empty;
        sb.AppendLine($"## Property Breakdown: `{TextVal(p.PropertyName)}`{resolvedNote}{subPart} on {EntityLabel(view, p.EntityGuid)} (Turn {TurnVal(view)}, Frame {FrameVal(resp)})");
        string? cleanedLocName = !string.IsNullOrWhiteSpace(p.LocalizedPropertyName)
            ? LateTelemetryInlineSummaries.CleanNativeMarkup(p.LocalizedPropertyName)
            : null;
        string locPart = !string.IsNullOrEmpty(cleanedLocName)
            ? $"LocalizedName=`{cleanedLocName}` | "
            : string.Empty;
        string stockPart = p.IsEditableStockProperty.HasValue
            ? $" | IsEditableStockProperty=`{BoolVal(p.IsEditableStockProperty)}`"
            : string.Empty;
        sb.AppendLine($"- **Live Property**: {locPart}CurrentValue = `{Num(p.CurrentValueExact)}`{stockPart}");
        var lines = p.Lines ?? new List<NativeBreakdownLineDto>();
        sb.AppendLine($"### Breakdown Lines ({lines.Count})");
        if (lines.Count == 0)
        {
            if (p.IsEditableStockProperty == true)
                sb.AppendLine("- Editable stock property (no active modifier lines; current live value shown above).");
            else
                sb.AppendLine("- None");
        }
        else
        {
            AppendPropertyBreakdownBullets(sb, lines, p.LineHierarchy, p.CurrentValueExact);
        }
        sb.AppendLine("Read-only native preview. No order sent.");
        return sb.ToString();
    }

    private static bool TryAddExact(decimal a, decimal b, out decimal result)
    {
        try
        {
            result = checked(a + b);
            return true;
        }
        catch (OverflowException)
        {
            result = 0m;
            return false;
        }
    }

    private static bool TrySubtractExact(decimal a, decimal b, out decimal result)
    {
        try
        {
            result = checked(a - b);
            return true;
        }
        catch (OverflowException)
        {
            result = 0m;
            return false;
        }
    }

    private static string ShortNum(decimal value) =>
        value.ToString("0.###", CultureInfo.InvariantCulture);

    private static void AppendPropertyBreakdownBullets(
        StringBuilder sb,
        List<NativeBreakdownLineDto> lines,
        List<PropertyBreakdownLineHierarchyDto>? hierarchy,
        decimal? currentValueExact = null)
    {
        bool hasHierarchy = hierarchy != null && hierarchy.Count == lines.Count;
        bool anyStructuredHierarchy = false;
        if (hasHierarchy)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                var h = hierarchy![i];
                if (h != null && (h.IsAggregateCategoryLine == true || (h.IndentationLevel.HasValue && h.IndentationLevel.Value > 0)))
                {
                    anyStructuredHierarchy = true;
                    break;
                }
            }
        }

        if (anyStructuredHierarchy)
            sb.AppendLine("- *Note*: Lines tagged `[Category Aggregate]` represent an aggregate/base group summarizing the indented child lines immediately below (do not double-count parent and child rows).");
        else
            sb.AppendLine("- *Note*: The first breakdown line may represent an aggregate/base group (do not blindly double-count with indented sub-lines).");

        bool hasSurplus = false;
        bool hasDeficit = false;
        for (int i = 0; i < lines.Count; i++)
        {
            string? bv = lines[i]?.BaseValue?.Trim();
            if (string.Equals(bv, "Surplus", StringComparison.OrdinalIgnoreCase)) hasSurplus = true;
            else if (string.Equals(bv, "Deficit", StringComparison.OrdinalIgnoreCase)) hasDeficit = true;
        }
        if (hasSurplus)
            sb.AppendLine("- *Note*: `Base=Surplus` is the engine `ForceMax` cap clamp trimming excess above the property maximum (not an underlying penalty).");
        if (hasDeficit)
            sb.AppendLine("- *Note*: `Base=Deficit` is the engine `ForceMin` floor clamp raising a value below the property minimum.");

        for (int i = 0; i < lines.Count; i++)
        {
            var row = lines[i];
            if (row == null) continue;
            var h = hasHierarchy ? hierarchy![i] : null;
            int indent = h?.IndentationLevel.HasValue == true && h.IndentationLevel.Value > 0
                ? Math.Min(h.IndentationLevel.Value, 4)
                : 0;
            bool isAgg = h?.IsAggregateCategoryLine == true;

            string baseText = TextVal(row.BaseValue);
            string desc = MarkupTextVal(row.Line);
            if (desc == "unknown" &&
                !string.IsNullOrWhiteSpace(row.BaseValue) &&
                !string.Equals(row.BaseValue.Trim(), "None", StringComparison.OrdinalIgnoreCase))
            {
                desc = $"({baseText} aggregate line; engine provides no text label)";
            }

            string? trimmedBase = row.BaseValue?.Trim();
            bool isSurplus = string.Equals(trimmedBase, "Surplus", StringComparison.OrdinalIgnoreCase);
            bool isDeficit = string.Equals(trimmedBase, "Deficit", StringComparison.OrdinalIgnoreCase);
            if (isSurplus && row.GainExact is decimal surplusGain && surplusGain < 0m)
            {
                if (currentValueExact is decimal cur && TrySubtractExact(cur, surplusGain, out decimal uncapped))
                    desc += $" — ForceMax cap clamp to `{ShortNum(cur)}` (uncapped `{ShortNum(uncapped)}`; not a penalty)";
                else
                    desc += " — ForceMax cap clamp (trims excess above property maximum; not a penalty)";
            }
            else if (isDeficit && row.GainExact is decimal deficitGain && deficitGain > 0m)
            {
                if (currentValueExact is decimal cur && TrySubtractExact(cur, deficitGain, out decimal unclamped))
                    desc += $" — ForceMin floor clamp to `{ShortNum(cur)}` (unclamped `{ShortNum(unclamped)}`)";
                else
                    desc += " — ForceMin floor clamp (raises value below property minimum)";
            }

            if (indent > 0)
            {
                string pad = new string(' ', indent * 2);
                sb.AppendLine($"{pad}- `{Signed(row.GainExact)}` | Base=`{baseText}` | {desc}");
            }
            else if (isAgg)
            {
                sb.AppendLine($"- [Category Aggregate] `{Signed(row.GainExact)}` | Base=`{baseText}` | {desc}");
            }
            else
            {
                sb.AppendLine($"- `{Signed(row.GainExact)}` | Base=`{baseText}` | {desc}");
            }
        }
    }

    private static string FormatDistrictFailures(
        EmpireCompleteHumanView view, NativeEmpireQueryResponse resp, DistrictPlacementFailuresPreviewDto p)
    {
        var sb = new StringBuilder(1024);
        sb.AppendLine($"## District Placement Failures: `{TextVal(p.DistrictName)}` in {CityLabel(view, p.SettlementGuid)} (Turn {TurnVal(view)}, Frame {FrameVal(resp)})");
        var tiles = p.Tiles ?? new List<DistrictTileFailureDto>();
        sb.AppendLine($"### Evaluated Tiles ({tiles.Count})");
        if (tiles.Count == 0)
        {
            sb.AppendLine("- None");
        }
        else
        {
            foreach (var t in tiles)
            {
                if (t == null) continue;
                sb.AppendLine($"- {CoordsTag(t.Column, t.Row, t.TileIndex)}: CanPlace=`{BoolVal(t.CanPlace)}`, FailureFlags=`{TextVal(t.FailureFlags)}`");
            }
        }
        sb.AppendLine("Read-only native preview (restricted to explored tiles of your settlement). No order sent.");
        return sb.ToString();
    }

    private static string FormatFortificationBreakdown(
        EmpireCompleteHumanView view, NativeEmpireQueryResponse resp, FortificationBreakdownPreviewDto p)
    {
        var sb = new StringBuilder(1024);
        sb.AppendLine($"## Fortification Breakdown: {CityLabel(view, p.SettlementGuid)} / `districtId={p.DistrictGuid}` (Turn {TurnVal(view)}, Frame {FrameVal(resp)})");
        sb.AppendLine(
            $"- **Live Fortification Header**: " +
            $"Settlement.Fortification=`{Num(p.SettlementFortificationExact)}`, " +
            $"Settlement.FortificationLevel=`{IntVal(p.SettlementFortificationLevel)}`, " +
            $"District.FortificationBonus=`{Num(p.DistrictFortificationBonusExact)}`, " +
            $"District.FortificationHealthRatio=`{Num(p.DistrictFortificationHealthRatioExact)}`");
        var parts = p.Parts ?? new List<FortificationBreakdownPartDto>();
        int nonNullParts = 0;
        int measuredParts = 0;
        decimal partsSum = 0m;
        bool sumOverflow = false;
        foreach (var part in parts)
        {
            if (part == null) continue;
            nonNullParts++;
            if (!part.GainExact.HasValue) continue;
            measuredParts++;
            if (!sumOverflow)
            {
                try { partsSum = checked(partsSum + part.GainExact.Value); }
                catch (OverflowException) { sumOverflow = true; }
            }
        }
        if (nonNullParts > 0)
        {
            string sumText = measuredParts > 0 && !sumOverflow ? Num(partsSum) : "unknown";
            string partialNote = measuredParts > 0 && measuredParts < nonNullParts
                ? $" (partial: {measuredParts}/{nonNullParts} parts with GainExact)"
                : string.Empty;
            string reconcileNote = string.Empty;
            if (measuredParts > 0 && !sumOverflow && p.SettlementFortificationExact is decimal settFort)
            {
                if (p.DistrictFortificationBonusExact is decimal distBonus &&
                    distBonus != 0m &&
                    TryAddExact(settFort, distBonus, out decimal combinedFort) &&
                    combinedFort == partsSum)
                {
                    reconcileNote =
                        $" (district total = citywide Settlement.Fortification `{ShortNum(settFort)}` + District.FortificationBonus `{ShortNum(distBonus)}`)";
                }
                else if (settFort != partsSum)
                {
                    reconcileNote =
                        $" (PartsSum is this district's combined total across all listed fortification parts; Settlement.Fortification `{ShortNum(settFort)}` is the citywide contribution)";
                }
            }
            sb.AppendLine($"- **PartsTotal**: PartsSum=`{sumText}`{partialNote}{reconcileNote}");
        }
        sb.AppendLine($"### Breakdown Parts ({parts.Count})");
        if (parts.Count == 0)
        {
            sb.AppendLine("- None");
        }
        else
        {
            bool hasCityAggregate = parts.Any(part =>
                part != null && string.Equals(part.SourceCategory?.Trim(), "City", StringComparison.OrdinalIgnoreCase));
            if (hasCityAggregate)
            {
                string propSelector = p.SettlementGuid > 0UL
                    ? $"{p.SettlementGuid.ToString(CultureInfo.InvariantCulture)}:prop:Fortification"
                    : "<cityId>:prop:Fortification";
                sb.AppendLine($"- *Note*: `Category=City` is the settlement's aggregate `Fortification` total; inspect `{propSelector}` for its individual wall/infrastructure sub-sources.");
            }

            foreach (var part in parts)
            {
                if (part == null) continue;
                string? cleanedLoc = !string.IsNullOrWhiteSpace(part.LocalizedSourceName)
                    ? LateTelemetryInlineSummaries.CleanNativeMarkup(part.LocalizedSourceName)
                    : null;
                string label = !string.IsNullOrEmpty(cleanedLoc)
                    ? cleanedLoc
                    : MarkupTextVal(part.SourceName ?? part.DescriptorName);
                bool isUnlabeledAggregate =
                    string.IsNullOrWhiteSpace(part.PropertyName) &&
                    label == "unknown" &&
                    (part.NumberOfSources is null or 0) &&
                    (string.IsNullOrWhiteSpace(part.SourceType) ||
                     string.Equals(part.SourceType.Trim(), "None", StringComparison.OrdinalIgnoreCase)) &&
                    !string.IsNullOrWhiteSpace(part.SourceCategory);
                if (isUnlabeledAggregate)
                {
                    sb.AppendLine(
                        $"- `{Signed(part.GainExact)}` | Base=`{TextVal(part.BaseValue)}` | " +
                        $"Category=`{TextVal(part.SourceCategory)}` (aggregate fortification part; engine reports no sub-source)");
                }
                else
                {
                    string propPart = !string.IsNullOrWhiteSpace(part.PropertyName)
                        ? $" | Property=`{TextVal(part.PropertyName)}`"
                        : string.Empty;
                    sb.AppendLine(
                        $"- `{Signed(part.GainExact)}`{propPart} | Base=`{TextVal(part.BaseValue)}` | " +
                        $"Category=`{TextVal(part.SourceCategory)}` | Type=`{TextVal(part.SourceType)}` | Count=`{IntVal(part.NumberOfSources)}` | Source={label}");
                }
            }
        }
        sb.AppendLine("Read-only native preview. No order sent.");
        return sb.ToString();
    }

    private static string FormatDepositExtraction(
        EmpireCompleteHumanView view, NativeEmpireQueryResponse resp, DepositExtractionPreviewDto p)
    {
        var sb = new StringBuilder(768);
        sb.AppendLine($"## Deposit Extraction Breakdown: `{TextVal(p.ResourceName)}` at {CoordsTag(p.Column, p.Row, p.TileIndex)} (Turn {TurnVal(view)}, Frame {FrameVal(resp)})");
        var lines = p.Lines ?? new List<NativeBreakdownLineDto>();
        sb.AppendLine($"### Resource Access Breakdown ({lines.Count})");
        AppendBreakdownBullets(sb, lines);
        sb.AppendLine("Read-only native preview. No order sent.");
        return sb.ToString();
    }

    private static void AppendTradeRoadGroup(
        StringBuilder sb, EmpireCompleteHumanView view, string heading, List<TradeNodeRoadCountEntryDto>? rows)
    {
        int count = rows != null ? rows.Count : 0;
        sb.AppendLine($"### {heading} ({count})");
        if (rows == null || rows.Count == 0)
        {
            sb.AppendLine("- None");
            return;
        }
        foreach (var r in rows)
        {
            if (r == null) continue;
            sb.AppendLine(
                $"- `{EmpireTag(view, r.EmpireIndex)}`: OverallResources=`{IntVal(r.OverallResources)}`, " +
                $"DifferentResources=`{IntVal(r.NumberOfDifferentResources)}`, IsFrozen=`{BoolVal(r.IsFrozen)}`, IsStolen=`{BoolVal(r.IsStolen)}`");
        }
    }

    private static string FormatTradeRoads(
        EmpireCompleteHumanView view, NativeEmpireQueryResponse resp, TradeRoadsPreviewDto p)
    {
        var sb = new StringBuilder(1024);
        sb.AppendLine($"## Trade Node Roads: {TerritoryLabel(view, p.TerritoryIndex)} (`nodeIndex={p.TradeNodeIndex}`) (Turn {TurnVal(view)}, Frame {FrameVal(resp)})");
        sb.AppendLine($"- **NodeTileIndex**: `{IntVal(p.NodeTileIndex)}` | **TradeRoadCountFlags**: `{TextVal(p.TradeRoadCountFlags)}`");
        AppendTradeRoadGroup(sb, view, "Selling Roads (Known Empires)", p.SellingRoads);
        AppendTradeRoadGroup(sb, view, "Buying Roads (Known Empires)", p.BuyingRoads);
        AppendTradeRoadGroup(sb, view, "Internal Roads (Known Empires)", p.InternalRoads);
        sb.AppendLine("Read-only native preview (restricted to empires known to you; IsStolen is withheld to prevent stealth-agent radar leaks). No order sent.");
        return sb.ToString();
    }

    private static string FormatMinorTendency(
        EmpireCompleteHumanView view, NativeEmpireQueryResponse resp, MinorTendencyPreviewDto p)
    {
        var sb = new StringBuilder(768);
        string? requestedAxis = resp.Selection?.AxisName?.Trim();
        string resolvedNote = !string.IsNullOrWhiteSpace(requestedAxis) &&
                              !string.IsNullOrWhiteSpace(p.AxisName) &&
                              !string.Equals(requestedAxis, p.AxisName.Trim(), StringComparison.OrdinalIgnoreCase)
            ? $" (resolved from '{CleanInline(requestedAxis)}')"
            : string.Empty;
        sb.AppendLine($"## Minor Ideology Tendency: {MinorLabel(view, p.MinorEmpireIndex)} / `{TextVal(p.AxisName)}`{resolvedNote} (Turn {TurnVal(view)}, Frame {FrameVal(resp)})");
        sb.AppendLine($"- **IsAxisActive**: `{BoolVal(p.IsAxisActive)}`");
        sb.AppendLine($"- **Values**: Current=`{IntVal(p.CurrentAxisValue)}`, Target=`{IntVal(p.TargetAxisValue)}`, LocalEmpire=`{IntVal(p.LocalEmpireAxisValue)}`");
        if (p.KnownInfluencingEmpires is not { } emps)
            sb.AppendLine("- **KnownInfluencingEmpires**: unknown");
        else
        {
            string empText = emps.Count == 0 ? "None known" : string.Join(", ", emps.Select(e => $"`{EmpireTag(view, e)}`"));
            sb.AppendLine($"- **KnownInfluencingEmpires ({emps.Count})**: {empText}");
        }
        sb.AppendLine("Read-only native preview (restricted to empires known to you). No order sent.");
        return sb.ToString();
    }

    private static string FormatMinorTreatyEffects(
        EmpireCompleteHumanView view, NativeEmpireQueryResponse resp, MinorTreatyEffectsPreviewDto p)
    {
        var sb = new StringBuilder(768);
        sb.AppendLine($"## Minor Treaty Effects: {MinorLabel(view, p.MinorEmpireIndex)} / `{TextVal(p.TreatyName)}` (Turn {TurnVal(view)}, Frame {FrameVal(resp)})");
        AppendStringBullets(sb, "EffectLines", p.EffectLines);
        if (p.TreatyName=="MercenaryCharter" && resp is { Succeeded:true, Selection:{} q } &&
            q.Kind==EmpirePreviewChecks.MinorTreatyEffectsKind && q.MinorEmpireIndex==p.MinorEmpireIndex &&
            q.MinorTreatyName==p.TreatyName && view?.Meta is {} meta && resp.SandboxFrame==meta.SandboxFrame &&
            q.Viewer==meta.EmpireIndex && q.Turn==meta.Turn && q.GameId==meta.GameId && q.LoadId==meta.LoadId &&
            view.Diplomacy?.KnownMinorFactions?.Where(k=>k?.MinorEmpireIndex==p.MinorEmpireIndex).Take(2).ToArray()
                is [{ RentableArmies:not null } m])
        {
            foreach (var row in m.RentableArmies)
            {
                var warning=EnginePanelInspector.CharterDefense(view,m,row);
                if (warning.Length>0) sb.AppendLine($"- Current visible army {row.ArmyGuid}. {warning}");
            }
        }
        sb.AppendLine("Read-only native preview. No order sent.");
        return sb.ToString();
    }

    private static string FormatUnitProperties(
        EmpireCompleteHumanView view, NativeEmpireQueryResponse resp, UnitPropertiesPreviewDto p)
    {
        var sb = new StringBuilder(1536);
        string subject = p.UnitGuid.HasValue
            ? UnitLabel(view, p.UnitGuid.Value)
            : $"`{TextVal(p.DefinitionName)}` (Context={(p.ContextGuid.HasValue ? EntityLabel(view, p.ContextGuid.Value) : "none")})";
        sb.AppendLine($"## Unit Properties Evaluation: {subject} (Turn {TurnVal(view)}, Frame {FrameVal(resp)})");
        sb.AppendLine($"- **Definition**: `{TextVal(p.DefinitionName)}` | **IsAir**: `{BoolVal(p.IsAir)}`, **IsNaval**: `{BoolVal(p.IsNaval)}`, **IsVehicle**: `{BoolVal(p.IsVehicle)}`");
        sb.AppendLine($"- **Combat**: BaseStrength=`{Num(p.BaseStrengthExact)}`, CombatStrength=`{Num(p.CombatStrengthExact)}`, AntiAir=`{Num(p.AntiAirCombatStrengthExact)}`, AttackRange=`{Num(p.AttackRangeExact)}`");
        string navalSpeedLabel = p.IsNaval == false && p.NavalSpeedExact.HasValue
            ? "EmbarkedNavalSpeed"
            : "NavalSpeed";
        sb.AppendLine($"- **Health**: Ratio=`{Num(p.HealthRatioExact)}`, HitPoints=`{Num(p.HitPointsExact)}`, Remaining=`{Num(p.RemainingHitPointsExact)}`, Missing=`{Num(p.MissingHitPointsExact)}`, Net=`{Signed(p.HitPointsNetExact)}`, Regen=`{Signed(p.HealthRegenExact)}` (ratio; ×100 = HP%/turn), RegenAfterBattle=`{Signed(p.HealthRegenAfterBattleExact)}`");
        sb.AppendLine($"- **Mobility & Vision**: MovementRatio=`{Num(p.MovementRatioExact)}`, LandSpeed=`{Num(p.LandSpeedExact)}`, {navalSpeedLabel}=`{Num(p.NavalSpeedExact)}`, VisionRange=`{Num(p.VisionRangeExact)}`");
        sb.AppendLine($"- **Attrition Ratios**: Attrition=`{Num(p.AttritionDamageRatioExact)}`, LostAtSea=`{Num(p.LostAtSeaDamageRatioExact)}`, Trespassing=`{Num(p.TrespassingDamageRatioExact)}`, SpyHunt=`{Num(p.SpyHuntDamageRatioExact)}`");
        sb.AppendLine($"- **Stealth**: Value=`{Num(p.StealthValueExact)}`, Max=`{Num(p.StealthMaxExact)}`, Regen=`{Signed(p.StealthRegenExact)}`, Detection=`{Num(p.StealthDetectionExact)}`");
        string popCostPart = p.PopCost is int pc && pc >= 0 ? $", PopCost=`{pc.ToString(CultureInfo.InvariantCulture)}`" : string.Empty;
        sb.AppendLine($"- **Upkeep & Service**: UnitUpkeep=`{Num(p.UnitUpkeepExact)}`{popCostPart}, Veterancy=`{Num(p.VeterancyExact)}`, UnitsKilled=`{Num(p.UnitsKilledExact)}`");
        var regenLines = p.HealthRegenBreakdown ?? new List<NativeBreakdownLineDto>();
        sb.AppendLine($"### Health Regen Breakdown ({regenLines.Count} lines; values in HP%/turn)");
        AppendBreakdownBullets(sb, regenLines);
        sb.AppendLine("Read-only native preview. No order sent.");
        return sb.ToString();
    }

    private static string FormatUnitVeterancy(
        EmpireCompleteHumanView view, NativeEmpireQueryResponse resp, UnitVeterancyPreviewDto p)
    {
        var sb = new StringBuilder(1024);
        sb.AppendLine($"## Unit Veterancy Evaluation: {UnitLabel(view, p.UnitGuid)} (Turn {TurnVal(view)}, Frame {FrameVal(resp)})");
        sb.AppendLine($"- **Level**: Current=`{Num(p.CurrentVeterancyLevelExact)}` | **IsMaxLevel**: `{BoolVal(p.IsMaxLevel)}`");
        sb.AppendLine($"- **Experience**: Current=`{Num(p.CurrentExperienceExact)}`, LowerThreshold=`{Num(p.LowerExperienceThresholdExact)}`, UpperThreshold=`{Num(p.UpperExperienceThresholdExact)}`");
        AppendStringBullets(sb, "AlreadyAppliedEffects", p.AlreadyAppliedEffects);
        AppendStringBullets(sb, "NextEffectsToUnlock", p.NextEffectsToUnlock);
        sb.AppendLine("Read-only native preview. No order sent.");
        return sb.ToString();
    }

    private static string FormatStatusEffects(
        EmpireCompleteHumanView view, NativeEmpireQueryResponse resp, StatusEffectsPreviewDto p)
    {
        var sb = new StringBuilder(1024);
        sb.AppendLine($"## Active Status Effects: {EntityLabel(view, p.EntityGuid)} (Turn {TurnVal(view)}, Frame {FrameVal(resp)})");
        var categories = p.Categories ?? new List<StatusCategoryEffectsDto>();
        sb.AppendLine($"### Status Categories ({categories.Count})");
        if (categories.Count == 0)
        {
            sb.AppendLine("- None");
        }
        else
        {
            foreach (var cat in categories)
            {
                if (cat == null) continue;
                sb.AppendLine($"#### Category `{TextVal(cat.CategoryName)}`");
                AppendStringBullets(sb, "LocalizedEffects", cat.LocalizedEffects);
                AppendStringBullets(sb, "CostModifierLines", cat.CostModifierLines);
            }
        }
        sb.AppendLine("Read-only native preview. No order sent.");
        return sb.ToString();
    }

    private static string FormatDistrictProperties(
        EmpireCompleteHumanView view, NativeEmpireQueryResponse resp, DistrictPropertiesPreviewDto p)
    {
        var city = view?.Settlements?.FirstOrDefault(s => s != null && s.SettlementGuid == p.SettlementGuid);
        DistrictCompleteState? built = null;
        if (city?.Districts != null)
        {
            if (p.DistrictGuid > 0UL)
                built = city.Districts.FirstOrDefault(d => d != null && d.DistrictGuid == p.DistrictGuid);
            if (built == null && p.TileIndex.HasValue && p.TileIndex.Value >= 0)
                built = city.Districts.FirstOrDefault(d =>
                    d != null && d.TileIndex == p.TileIndex.Value &&
                    string.Equals(d.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase));
        }

        string? defName = !string.IsNullOrWhiteSpace(p.DistrictDefinitionName)
            ? p.DistrictDefinitionName.Trim()
            : built?.DefinitionName?.Trim();
        string? rawLoc = !string.IsNullOrWhiteSpace(built?.LocalizedName) &&
                         !built.LocalizedName.TrimStart().StartsWith("%", StringComparison.Ordinal)
            ? LateTelemetryInlineSummaries.CleanNativeMarkup(built.LocalizedName)
            : null;
        if (string.IsNullOrWhiteSpace(rawLoc) && !string.IsNullOrWhiteSpace(defName))
            rawLoc = OfficialEnglishLocalization.ResolveOfficialTitle(defName);
        string? locName = !string.IsNullOrWhiteSpace(rawLoc) &&
                          !string.Equals(rawLoc, defName, StringComparison.OrdinalIgnoreCase)
            ? CleanInline(rawLoc)
            : null;

        int? tileIndex = p.TileIndex ?? (built != null && built.TileIndex >= 0 ? built.TileIndex : null);
        int? col = p.Column ?? (built != null && tileIndex.HasValue && built.TileIndex == tileIndex.Value && built.Column >= 0 ? built.Column : null);
        int? row = p.Row ?? (built != null && tileIndex.HasValue && built.TileIndex == tileIndex.Value && built.Row >= 0 ? built.Row : null);
        string locTag = tileIndex.HasValue
            ? CoordsTag(col, row, tileIndex.Value)
            : "TileIndex=`unknown`";

        int? terrIdx = null;
        if (tileIndex.HasValue && view?.Map?.ExploredHexTiles != null)
        {
            var hx = view.Map.ExploredHexTiles.FirstOrDefault(h => h != null && h.TileIndex == tileIndex.Value && h.TerritoryIndex >= 0);
            if (hx != null) terrIdx = hx.TerritoryIndex;
        }
        if (!terrIdx.HasValue && city != null && city.MainTerritoryIndex >= 0 &&
            (city.AttachedTerritoryIndices == null || city.AttachedTerritoryIndices.Count == 0 ||
             (city.AttachedTerritoryIndices.Count == 1 && city.AttachedTerritoryIndices[0] == city.MainTerritoryIndex)))
        {
            terrIdx = city.MainTerritoryIndex;
        }
        string terrTag = terrIdx.HasValue ? $"Terr#{terrIdx.Value.ToString(CultureInfo.InvariantCulture)}" : "Terr#unknown";
        string mainBoroughTag = built != null ? (built.IsMainBorough ? "True" : "False") : "unknown";
        string namePart = !string.IsNullOrEmpty(locName)
            ? $"**{locName}** (`{TextVal(defName)}`) | "
            : string.Empty;

        int? wallFortLevel = built?.FortificationLevel;
        bool? isFortified = built != null ? built.IsFortified : null;
        string fortifiedTag = isFortified.HasValue ? (isFortified.Value ? "True" : "False") : "unknown";

        var sb = new StringBuilder(1024);
        sb.AppendLine($"## District Properties: {CityLabel(view, p.SettlementGuid)} / `districtId={p.DistrictGuid}` (Turn {TurnVal(view)}, Frame {FrameVal(resp)})");
        sb.AppendLine(
            $"- **Identity**: {namePart}Definition=`{TextVal(defName)}` | Location={locTag} | " +
            $"{terrTag} | MainBorough=`{mainBoroughTag}` | " +
            $"Status=`{TextVal(p.DistrictStatus)}` | InactiveFlags=`{TextVal(p.InactiveFlags)}`");
        sb.AppendLine(
            $"- **Net Yields (FIMS)**: Food=`{Signed(p.FoodNetExact)}`, Industry=`{Signed(p.IndustryNetExact)}`, " +
            $"Money=`{Signed(p.MoneyNetExact)}`, Science=`{Signed(p.ScienceNetExact)}`, " +
            $"Influence=`{Signed(p.InfluenceNetExact)}`, Faith=`{Signed(p.FaithNetExact)}`");
        sb.AppendLine(
            $"- **Stability & Pollution**: PublicOrderNet=`{Signed(p.PublicOrderNetExact)}`, " +
            $"PollutionNet=`{Signed(p.PollutionNetExact)}`, PollutionHealingNet=`{Signed(p.PollutionHealingNetExact)}`");
        sb.AppendLine(
            $"- **Defense & Stealth**: WallFortificationLevel=`{IntVal(wallFortLevel)}` (IsFortified=`{fortifiedTag}`), " +
            $"CombatFortificationBonus=`{Num(p.FortificationBonusExact)}`, " +
            $"FortificationHealthRatio=`{Num(p.FortificationHealthRatioExact)}`, " +
            $"StealthDetection=`{Num(p.StealthDetectionExact)}`");
        if (p.FortificationBonusExact == 0m &&
            (isFortified == true || wallFortLevel is > 0 || p.FortificationHealthRatioExact is > 0m))
        {
            string fortSel = p.SettlementGuid > 0UL && p.DistrictGuid > 0UL
                ? $"{p.SettlementGuid.ToString(CultureInfo.InvariantCulture)}:fortification:{p.DistrictGuid.ToString(CultureInfo.InvariantCulture)}"
                : "<cityId>:fortification:<districtId>";
            sb.AppendLine(
                $"- *Fortification Note*: `WallFortificationLevel` reflects the settlement wall/fortification tier inherited by fortified districts, " +
                $"whereas `CombatFortificationBonus=0` is this district's own additive combat-strength bonus on top of `Settlement.Fortification` " +
                $"(expected for non-defensive districts even when walls are intact at `FortificationHealthRatio={Num(p.FortificationHealthRatioExact)}`; " +
                $"total combat wall strength = `Settlement.Fortification + District.FortificationBonus`, inspectable via `{fortSel}`).");
        }
        sb.AppendLine("Read-only native preview (viewer-owned district only). No order sent.");
        return sb.ToString();
    }
}
