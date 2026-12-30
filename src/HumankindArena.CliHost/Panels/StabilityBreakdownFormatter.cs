using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // Never reconstruct an unlabelled modifier from an assumed city base or map-wide constants.
    private static bool IsOrderClamp(PropertyBreakdownLineDto line)
        => line.Operation is "Min" or "Max" or "ClampMax" or "ClampMin" ||
           line.Label.Contains("ClampMax", StringComparison.OrdinalIgnoreCase) ||
           line.Label.Contains("ClampMin", StringComparison.OrdinalIgnoreCase);

    public static decimal? ComputeUncappedStabilitySum(SettlementCompleteState s)
    {
        if (s?.StabilityBreakdown is not { Count: > 0 } rows || rows.Any(r => r == null || ModifierGain(r) == null))
            return null;
        var gains = rows.Where(l => !IsOrderClamp(l)).ToArray();
        if (gains.Length == 0 || (s.LiveMeasures == null && !rows.Any(IsOrderClamp) &&
            gains.Any(l => l.Label == "Settlement")))
            return null;
        try { return gains.Sum(x => ModifierGain(x)!.Value); }
        catch (OverflowException ex) { RecordPanelDiagnostic("uncappedStabSum", ex); return null; }
    }

    private static int _panelDiagnosticErrorCount;
    private static string? _lastPanelDiagnosticError;
    public static int PanelDiagnosticErrorCount => System.Threading.Volatile.Read(ref _panelDiagnosticErrorCount);
    public static string? LastPanelDiagnosticError => System.Threading.Volatile.Read(ref _lastPanelDiagnosticError);

    internal static void RecordPanelDiagnostic(string site, Exception ex)
    {
        System.Threading.Interlocked.Increment(ref _panelDiagnosticErrorCount);
        System.Threading.Volatile.Write(ref _lastPanelDiagnosticError, $"{site}:{ex.GetType().Name}");
    }

    internal static string FormatSettlementStabilityHeader(SettlementCompleteState s, EmpireCompleteHumanView view)
    {
        decimal? curVal = CityReadings.Stability(s);
        decimal? tgtVal = CityReadings.Target(s);
        string cur = CityReadings.Text(curVal);
        string tgt = CityReadings.Text(tgtVal);
        string curOrder = ResolveCurrentPublicOrderState(s, view);
        string tgtOrder = ResolveTargetPublicOrderState(s, view);
        string driftPart = curVal.HasValue && tgtVal.HasValue && curVal.Value != tgtVal.Value &&
                           s.LiveMeasures?.NativePublicOrderGainPoints is decimal drift
            ? $", drift {SignedStab(drift)}/t"
            : string.Empty;
        bool? crisis = s.LiveMeasures?.IsInCrisis ?? s.IsInCrisis;
        string crisisPart = crisis.HasValue ? $", UI crisis={crisis.Value}" : string.Empty;
        return $"Stability={cur}% -> target {tgt}% (now -> target: `{curOrder}` -> `{tgtOrder}`{driftPart}{crisisPart})";
    }

    internal static string? ResolveBlankClampLabel(PropertyBreakdownLineDto line, SettlementCompleteState? s = null)
    {
        if (line == null) return null;
        if (line.BaseValueCode == 2 || string.Equals(line.BaseValue?.Trim(), "Surplus", StringComparison.OrdinalIgnoreCase))
            return FormatCapClampLabel(s);
        if (line.BaseValueCode == 3 || string.Equals(line.BaseValue?.Trim(), "Deficit", StringComparison.OrdinalIgnoreCase))
            return FormatFloorClampLabel(s);
        return null;
    }

    private static string FormatCapClampLabel(SettlementCompleteState? s)
    {
        string pct = "100";
        if (s?.LiveMeasures?.PublicOrderMaximum is float maxP && float.IsFinite(maxP) && maxP > 0f)
            pct = CityReadings.Text(CityReadings.Value(null, maxP));
        else if (s != null && CityReadings.Target(s) is decimal tgt && tgt > 0m)
            pct = CityReadings.Text(tgt);
        return $"CapClamp ({pct}% cap)";
    }

    private static string FormatFloorClampLabel(SettlementCompleteState? s)
    {
        string pct = "0";
        if (s?.LiveMeasures?.PublicOrderMinimum is float minP && float.IsFinite(minP) && minP >= 0f)
            pct = CityReadings.Text(CityReadings.Value(null, minP));
        else if (s != null && CityReadings.Target(s) is decimal tgt && tgt >= 0m)
            pct = CityReadings.Text(tgt);
        return $"FloorClamp ({pct}% floor)";
    }

    private static string SignedStab(decimal value) =>
        value.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture);

    private static bool IsTooltipBulletChild(string? rawLabel) =>
        !string.IsNullOrEmpty(rawLabel) &&
        (rawLabel.Contains("[Bulletpoint]", StringComparison.OrdinalIgnoreCase) ||
         rawLabel.Contains("[Bullet]", StringComparison.OrdinalIgnoreCase));

    private static readonly Regex NativeStabilityPrefixRegex = new(
        @"^[+-]?\d+(?:\.\d+)?%?\s+Stability\s+(?:from|as|for|in|of|on|per|by)\s+(.+)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ParentheticalSuffixRegex = new(
        @"^(.+?)\s*\([^()]+\)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static string CleanTooltipNodeLabel(string? rawLabel)
    {
        string clean = LateTelemetryInlineSummaries.CleanNativeMarkup(rawLabel).Trim();
        var m = NativeStabilityPrefixRegex.Match(clean);
        if (m.Success)
        {
            string stripped = m.Groups[1].Value.Trim();
            if (stripped.Length > 0)
                return stripped;
        }
        if (clean.StartsWith("from ", StringComparison.OrdinalIgnoreCase) && clean.Length > 5)
            clean = clean[5..].Trim();
        return clean;
    }

    private static void AddExclusionLabel(HashSet<string> labels, string? label)
    {
        if (string.IsNullOrWhiteSpace(label)) return;
        string trimmed = label.Trim();
        labels.Add(trimmed);
        var m = ParentheticalSuffixRegex.Match(trimmed);
        if (m.Success)
        {
            string baseName = m.Groups[1].Value.Trim();
            if (baseName.Length > 0)
                labels.Add(baseName);
        }
    }

    private static bool IsDistrictAggregateLabel(string label) =>
        label.Equals("District", StringComparison.OrdinalIgnoreCase) ||
        label.Equals("Districts", StringComparison.OrdinalIgnoreCase);

    private static string ResolveCleanDistrictName(PropertyBreakdownLineDto row)
    {
        string raw = LateTelemetryInlineSummaries.CleanNativeMarkup(row.Label).Trim();
        int bracketIdx = raw.LastIndexOf(" [", StringComparison.Ordinal);
        if (bracketIdx > 0 && raw.EndsWith("]", StringComparison.Ordinal))
            raw = raw[..bracketIdx].Trim();
        if ((raw.Length == 0 ||
             raw.StartsWith("Extension_", StringComparison.OrdinalIgnoreCase) ||
             (!string.IsNullOrWhiteSpace(row.DescriptorName) &&
              string.Equals(raw, row.DescriptorName.Trim(), StringComparison.OrdinalIgnoreCase))) &&
            !string.IsNullOrWhiteSpace(row.DescriptorName))
        {
            string? resolved = OfficialEnglishLocalization.ResolveOfficialTitle(row.DescriptorName, raw);
            if (!string.IsNullOrWhiteSpace(resolved))
                raw = resolved.Trim();
        }
        if (raw.Length == 0)
            raw = row.DescriptorName?.Trim() ?? "District";
        return raw;
    }

    private static bool TryCollectDistrictSubRows(
        IReadOnlyList<PropertyBreakdownLineDto> rawRows,
        decimal parentGain,
        HashSet<string> otherTopLabels,
        bool hasCulturalWonderTopNode,
        bool filterBySign,
        out List<(string Name, decimal Gain)> kept)
    {
        kept = new List<(string Name, decimal Gain)>();
        decimal sum = 0m;
        foreach (var row in rawRows)
        {
            if (row == null || IsOrderClamp(row)) continue;
            if (!string.Equals(row.SourceType?.Trim(), "District", StringComparison.OrdinalIgnoreCase)) continue;
            if (ModifierGain(row) is not decimal g || g == 0m) continue;
            if (hasCulturalWonderTopNode &&
                !string.IsNullOrWhiteSpace(row.DescriptorName) &&
                row.DescriptorName.Contains("ArtificialWonder", StringComparison.OrdinalIgnoreCase))
                continue;

            string cleanName = ResolveCleanDistrictName(row);
            if (otherTopLabels.Contains(cleanName)) continue;
            if (!string.IsNullOrWhiteSpace(row.DescriptorName))
            {
                string? official = OfficialEnglishLocalization.ResolveOfficialTitle(row.DescriptorName);
                if (!string.IsNullOrWhiteSpace(official) && otherTopLabels.Contains(official.Trim()))
                    continue;
            }

            if (filterBySign && (parentGain > 0m ? g <= 0m : g >= 0m))
                continue;

            try { sum = checked(sum + g); }
            catch (OverflowException ex) { RecordPanelDiagnostic("districtSubSum", ex); return false; }
            kept.Add((cleanName, g));
        }

        if (kept.Count == 0)
            return false;

        try { return Math.Abs(sum - parentGain) <= 0.05m; }
        catch (OverflowException ex) { RecordPanelDiagnostic("districtSubDiff", ex); return false; }
    }

    private static string? TryBuildFailClosedDistrictSubSummary(
        SettlementCompleteState s,
        decimal parentGain,
        HashSet<string> otherTopLabels,
        bool hasCulturalWonderTopNode,
        int districtAggregateNodeCount)
    {
        if (s.StabilityBreakdown is not { Count: > 0 } rawRows)
            return null;

        List<(string Name, decimal Gain)> kept = new();
        bool matched = parentGain != 0m &&
            TryCollectDistrictSubRows(rawRows, parentGain, otherTopLabels, hasCulturalWonderTopNode, filterBySign: true, out kept);
        if (!matched && districtAggregateNodeCount == 1)
            matched = TryCollectDistrictSubRows(rawRows, parentGain, otherTopLabels, hasCulturalWonderTopNode, filterBySign: false, out kept);
        if (!matched)
            return null;

        var grouped = new Dictionary<(string Name, decimal UnitGain), (string DisplayName, int Count, decimal UnitGain)>();
        foreach (var (name, g) in kept)
        {
            var key = (name.ToLowerInvariant(), g);
            if (!grouped.TryGetValue(key, out var acc))
                grouped[key] = (name, 1, g);
            else
                grouped[key] = (acc.DisplayName, acc.Count + 1, g);
        }

        var items = new List<(string Name, decimal GroupSum, string Text)>(grouped.Count);
        foreach (var acc in grouped.Values)
        {
            decimal groupSum;
            try { groupSum = checked(acc.UnitGain * acc.Count); }
            catch (OverflowException ex) { RecordPanelDiagnostic("districtSubGroup", ex); return null; }
            string text = acc.Count > 1
                ? $"{acc.Count.ToString(CultureInfo.InvariantCulture)}x {acc.DisplayName} {SignedStab(groupSum)}"
                : $"{acc.DisplayName} {SignedStab(groupSum)}";
            items.Add((acc.DisplayName, groupSum, text));
        }

        items.Sort((a, b) =>
        {
            int cmpAbs = Math.Abs(b.GroupSum).CompareTo(Math.Abs(a.GroupSum));
            if (cmpAbs != 0) return cmpAbs;
            int cmpSigned = a.GroupSum.CompareTo(b.GroupSum);
            if (cmpSigned != 0) return cmpSigned;
            return StringComparer.Ordinal.Compare(a.Name, b.Name);
        });

        return "[Districts: " + string.Join(", ", items.Select(i => i.Text)) + "]";
    }

    private sealed class StbParentNode
    {
        public string Label = string.Empty;
        public decimal? Gain;
        public List<(string Label, decimal? Gain)> Children = new();
    }

    private static string FormatHierarchicalStabilityTooltipBreakdown(
        SettlementCompleteState s,
        IReadOnlyList<PropertyBreakdownLineDto> tipRows,
        out string header)
    {
        var topNodes = new List<StbParentNode>(tipRows.Count);
        var clampNodes = new List<(string Label, decimal? Gain)>(2);

        foreach (var row in tipRows)
        {
            if (row == null) continue;
            decimal? gain = ModifierGain(row);
            bool isBullet = IsTooltipBulletChild(row.Label);
            string clean = CleanTooltipNodeLabel(row.Label);
            bool isBlank = string.IsNullOrWhiteSpace(clean);

            if (isBullet && topNodes.Count > 0)
            {
                topNodes[^1].Children.Add((clean.Length > 0 ? clean : "Unknown", gain));
                continue;
            }

            if (isBlank)
            {
                string? clampLabel = ResolveBlankClampLabel(row, s);
                if (clampLabel == null && IsOrderClamp(row) && gain.HasValue && gain.Value != 0m)
                    clampLabel = gain.Value < 0m ? FormatCapClampLabel(s) : FormatFloorClampLabel(s);
                if (clampLabel != null)
                {
                    clampNodes.Add((clampLabel, gain));
                    continue;
                }
            }

            string label = clean.Length > 0
                ? clean
                : (!string.IsNullOrWhiteSpace(row.BaseValue) ? row.BaseValue.Trim() : "Unlabelled");
            topNodes.Add(new StbParentNode { Label = label, Gain = gain });
        }

        var otherTopLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool hasCulturalWonderTopNode = false;
        int districtAggregateNodeCount = 0;
        foreach (var node in topNodes)
        {
            if (IsDistrictAggregateLabel(node.Label))
            {
                districtAggregateNodeCount++;
                continue;
            }
            AddExclusionLabel(otherTopLabels, node.Label);
            if (node.Label.Contains("Cultural Wonder", StringComparison.OrdinalIgnoreCase))
                hasCulturalWonderTopNode = true;
            foreach (var child in node.Children)
            {
                AddExclusionLabel(otherTopLabels, child.Label);
                if (child.Label.Contains("Cultural Wonder", StringComparison.OrdinalIgnoreCase))
                    hasCulturalWonderTopNode = true;
            }
        }

        decimal? stbUncappedSum = null;
        if (topNodes.Count > 0 && topNodes.All(n => n.Gain.HasValue))
        {
            try
            {
                decimal acc = 0m;
                foreach (var n in topNodes) acc = checked(acc + n.Gain!.Value);
                stbUncappedSum = acc;
            }
            catch (OverflowException) { stbUncappedSum = null; }
        }

        var renderedNodes = new List<string>(topNodes.Count);
        foreach (var node in topNodes)
        {
            string gainText = node.Gain.HasValue ? SignedStab(node.Gain.Value) : "unknown";
            string entry = $"{gainText} {node.Label}";
            if (node.Children.Count > 0)
            {
                string childrenText = string.Join(", ", node.Children.Select(c =>
                    $"{c.Label} {(c.Gain.HasValue ? SignedStab(c.Gain.Value) : "unknown")}"));
                entry += $" [incl.: {childrenText}]";
            }
            else if (node.Gain.HasValue && IsDistrictAggregateLabel(node.Label))
            {
                string? distSub = TryBuildFailClosedDistrictSubSummary(
                    s, node.Gain.Value, otherTopLabels, hasCulturalWonderTopNode, districtAggregateNodeCount);
                if (distSub != null)
                    entry += " " + distSub;
            }
            renderedNodes.Add(entry);
        }

        string body = string.Join(", ", renderedNodes);
        if (clampNodes.Count > 0)
        {
            decimal? clampSum = null;
            if (clampNodes.All(c => c.Gain.HasValue))
            {
                try
                {
                    decimal acc = 0m;
                    foreach (var c in clampNodes) acc = checked(acc + c.Gain!.Value);
                    clampSum = acc;
                }
                catch (OverflowException) { clampSum = null; }
            }

            string clampStr = string.Join(", ", clampNodes.Select(c =>
                $"{c.Label} {(c.Gain.HasValue ? SignedStab(c.Gain.Value) : "unknown")}"));

            if (stbUncappedSum.HasValue && clampSum.HasValue)
            {
                decimal? clamped = null;
                try { clamped = checked(stbUncappedSum.Value + clampSum.Value); }
                catch (OverflowException) { clamped = null; }

                if (clamped.HasValue)
                {
                    string tail = $"Uncapped={SignedStab(stbUncappedSum.Value)}% | {clampStr} -> Clamped={CityReadings.Text(clamped)}%";
                    body = body.Length > 0 ? $"{body} | {tail}" : tail;
                    header = clampSum.Value < 0m
                        ? $"Uncapped=`{CityReadings.Text(stbUncappedSum)}%` -> Clamped=`{CityReadings.Text(clamped)}%` (**`+{CityReadings.Text(-clampSum.Value)}%` buffer above {CityReadings.Text(clamped)}% cap**)"
                        : (clampSum.Value > 0m
                            ? $"Uncapped=`{CityReadings.Text(stbUncappedSum)}%` -> Clamped=`{CityReadings.Text(clamped)}%` (floored at {CityReadings.Text(clamped)}%)"
                            : $"Uncapped=`{CityReadings.Text(stbUncappedSum)}%`");
                    return body;
                }
            }

            body = body.Length > 0 ? $"{body} | {clampStr}" : clampStr;
            header = stbUncappedSum.HasValue
                ? $"Uncapped=`{CityReadings.Text(stbUncappedSum)}%`"
                : "Native tooltip breakdown";
            return body;
        }

        header = stbUncappedSum.HasValue
            ? $"Uncapped=`{CityReadings.Text(stbUncappedSum)}%`"
            : "Native tooltip breakdown";
        return body;
    }

    public static (string UncappedHeader, string FormattedLines) FormatStabilityBreakdownWithUncapped(SettlementCompleteState s)
    {
        if (s == null) return (string.Empty, string.Empty);

        if (s.StabilityTooltipBreakdown is { Count: > 0 } tipRows)
        {
            string formattedStb = FormatHierarchicalStabilityTooltipBreakdown(s, tipRows, out string stbHeader);
            if (!string.IsNullOrEmpty(formattedStb))
                return (stbHeader, formattedStb);
        }

        var lines = s.StabilityBreakdown;
        if (lines == null || lines.Count == 0)
            return (string.Empty, string.Empty);

        if (ComputeUncappedStabilitySum(s) is not decimal sum)
        {
            var fallbackItems = new List<CompactBreakdownItem>(lines.Count);
            foreach (var row in lines)
            {
                if (row == null) continue;
                var gain = ModifierGain(row);
                bool isGameCity = row.Label == "GameEffect_City" && gain.HasValue;
                string loc = row.TerritoryIndex is int t ? $"Terr#{t.ToString(CultureInfo.InvariantCulture)} " : string.Empty;
                string lbl = isGameCity
                    ? "City (`GameEffect_City`)"
                    : (row.BaseValueCode.HasValue
                        ? LateTelemetryInlineSummaries.CleanNativeMarkup(row.Label)
                        : FormatBreakdownModifierLabel(row.Label));
                string opKey = row.Operation ?? string.Empty;
                string dispOp = isGameCity || string.IsNullOrEmpty(opKey) ? string.Empty : " [" + opKey + "]";
                string verbatim = isGameCity
                    ? $"City (`GameEffect_City`): `{CityReadings.Text(gain!.Value, "+0.###;-0.###;0")}`"
                    : FormatNativeLine(row);
                fallbackItems.Add(new CompactBreakdownItem(loc, lbl, opKey, dispOp, gain, verbatim, !IsOrderClamp(row)));
            }
            return ("Uncapped total unavailable", FormatCompactBreakdownItems(fallbackItems));
        }

        decimal delta;
        try { delta = lines.Where(IsOrderClamp).Sum(l => ModifierGain(l)!.Value); }
        catch (OverflowException) { return ("Uncapped total unavailable", FormatCompactCityBreakdown(lines)); }
        decimal? target = CityReadings.Target(s);
        bool agrees;
        try { agrees = target.HasValue && checked(sum + delta) == target.Value; }
        catch (OverflowException) { agrees = false; }
        var items = new List<CompactBreakdownItem>(lines.Count);
        foreach (var row in lines)
        {
            var gain = ModifierGain(row)!.Value;
            string loc = row.TerritoryIndex is int t ? $"Terr#{t.ToString(CultureInfo.InvariantCulture)} " : string.Empty;
            string label = row.BaseValueCode.HasValue
                ? LateTelemetryInlineSummaries.CleanNativeMarkup(row.Label)
                : FormatBreakdownModifierLabel(row.Label);
            string opKey = row.Operation ?? string.Empty;
            if (IsOrderClamp(row))
            {
                if (gain == 0 || !agrees)
                {
                    string clampOp = string.IsNullOrEmpty(opKey) ? string.Empty : " [" + opKey + "]";
                    items.Add(new CompactBreakdownItem(loc, label, opKey, clampOp, gain, FormatNativeLine(row), allowCollapse: false));
                    continue;
                }
                label = (string.IsNullOrEmpty(row.DescriptorName) ? "" : label + " ") +
                    $"{(gain < 0 ? "Cap" : "Floor")}Clamp_{CityReadings.Text(target)}%";
                items.Add(new CompactBreakdownItem(loc, label, opKey, string.Empty, gain, $"{label}: `{CityReadings.Text(gain, "+0.###;-0.###;0")}`", allowCollapse: false));
                continue;
            }
            if (row.Label == "Settlement" && delta != 0) label = "SettlementBase";
            else if (row.Label == "GameEffect_City") label = "City (`GameEffect_City`)";
            string dispOp = string.IsNullOrEmpty(opKey) || string.Equals(opKey, "Add", StringComparison.Ordinal)
                ? string.Empty
                : " [" + opKey + "]";
            string verbatim = $"{loc}{label}: `{CityReadings.Text(gain, "+0.###;-0.###;0")}`";
            items.Add(new CompactBreakdownItem(loc, label, opKey, dispOp, gain, verbatim, allowCollapse: true));
        }
        string header = $"Uncapped=`{CityReadings.Text(sum)}%`";
        if (agrees && delta < 0)
            header += $" -> Clamped=`{CityReadings.Text(target)}%` (**`+{CityReadings.Text(-delta)}%` buffer above {CityReadings.Text(target)}% cap**)";
        else if (agrees && delta > 0)
            header += $" -> Clamped=`{CityReadings.Text(target)}%` (floored at {CityReadings.Text(target)}%)";
        else if (!agrees) header += $" · observed target {CityReadings.Text(target)}%";
        return (header, FormatCompactBreakdownItems(items));
    }
}
