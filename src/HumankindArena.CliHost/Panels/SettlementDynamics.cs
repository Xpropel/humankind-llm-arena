using System.Globalization;
using System.Reflection;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // InfluenceBreakdownWorker returns per-source gains only. Keep the displayed sum
    // separate from native Yields, and never turn a missing or partial list into a zero.
    internal readonly record struct CollapsedBreakdownRow(string Text, decimal? Gain, string? Operation);

    private static bool IsAdditiveBreakdownOp(string? op) =>
        string.IsNullOrEmpty(op) ||
        string.Equals(op, "Add", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(op, "Sub", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(op, "Percent", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(op, "PercentAdd", StringComparison.OrdinalIgnoreCase);

    internal static List<CollapsedBreakdownRow> CollapseAdditiveBreakdownRows(
        IReadOnlyList<PropertyBreakdownLineDto?> lines,
        Func<PropertyBreakdownLineDto, string>? customFormatter = null)
    {
        var result = new List<CollapsedBreakdownRow>(lines.Count);
        var groups = new Dictionary<(string Loc, string Label, string OpKey, decimal Gain), List<(string Loc, string Label, string DispOp, decimal Gain, string Verbatim, string? RawOp)>>();
        foreach (var row in lines)
        {
            if (row == null)
            {
                result.Add(new CollapsedBreakdownRow("unknown modifier", null, null));
                continue;
            }
            string loc = row.TerritoryIndex is int t ? $"Terr#{t.ToString(CultureInfo.InvariantCulture)} " : string.Empty;
            string label = row.BaseValueCode.HasValue
                ? LateTelemetryInlineSummaries.CleanNativeMarkup(row.Label)
                : FormatBreakdownModifierLabel(row.Label);
            string opKey = row.Operation ?? string.Empty;
            string dispOp = string.IsNullOrEmpty(opKey) ? string.Empty : " [" + opKey + "]";
            string nativeText = FormatNativeLine(row);
            string verbatim = customFormatter != null ? customFormatter(row) : nativeText;
            decimal? gain = ModifierGain(row);
            bool allowCollapse = IsAdditiveBreakdownOp(opKey) &&
                gain.HasValue && gain.Value != 0m &&
                (customFormatter == null || string.Equals(verbatim, nativeText, StringComparison.Ordinal));
            if (!allowCollapse)
            {
                result.Add(new CollapsedBreakdownRow(verbatim, gain, row.Operation));
                continue;
            }
            var key = (loc, label, opKey, gain!.Value);
            if (!groups.TryGetValue(key, out var bucket))
            {
                bucket = new List<(string, string, string, decimal, string, string?)>();
                groups[key] = bucket;
            }
            bucket.Add((loc, label, dispOp, gain.Value, verbatim, row.Operation));
        }
        foreach (var kv in groups)
        {
            var group = kv.Value;
            if (group.Count < 3)
            {
                foreach (var it in group) result.Add(new CollapsedBreakdownRow(it.Verbatim, it.Gain, it.RawOp));
                continue;
            }
            decimal unit = kv.Key.Gain;
            decimal total;
            try { total = checked(unit * group.Count); }
            catch (OverflowException)
            {
                foreach (var it in group) result.Add(new CollapsedBreakdownRow(it.Verbatim, it.Gain, it.RawOp));
                continue;
            }
            var first = group[0];
            string prefix = $"{first.Loc}{first.Label}{first.DispOp}";
            string unitText = CityReadings.Text(unit, "+0.###;-0.###;0");
            string totalText = CityReadings.Text(total, "+0.###;-0.###;0");
            result.Add(new CollapsedBreakdownRow(
                $"{prefix} (x{group.Count.ToString(CultureInfo.InvariantCulture)} @ {unitText} = {totalText})",
                total,
                first.RawOp));
        }
        return result;
    }

    internal static string? InfluenceReading(SettlementCompleteState city)
    {
        if (city.Yields.Influence.HasValue) return city.Yields.Influence.Value.ToString("+0.###;-0.###;0");
        if (city.InfluenceBreakdownAvailable != true || city.InfluenceBreakdown is not { Count: > 0 } rows ||
            rows.Any(x => !x.GainExact.HasValue)) return null;
        return rows.Sum(x => x.GainExact!.Value).ToString("+0.###;-0.###;0") + " (source sum)";
    }

    public static string FormatNativeLine(PropertyBreakdownLineDto line) =>
        FormatNativeLineCore(line, quoteAmount: true);

    internal static string FormatNativeLinePlain(PropertyBreakdownLineDto line) =>
        FormatNativeLineCore(line, quoteAmount: false);

    private static string FormatNativeLineCore(PropertyBreakdownLineDto line, bool quoteAmount, string? annotation = null)
    {
        string location = line.TerritoryIndex is int t ? $"Terr#{t} " : "";
        string label = line.BaseValueCode.HasValue
            ? LateTelemetryInlineSummaries.CleanNativeMarkup(line.Label)
            : FormatBreakdownModifierLabel(line.Label);
        if (string.IsNullOrWhiteSpace(label) && ResolveBlankClampLabel(line) is string clampLabel)
            label = clampLabel;
        string operation = string.IsNullOrEmpty(line.Operation) ? "" : " [" + line.Operation + "]";
        string suffix = string.IsNullOrEmpty(annotation) ? "" : " " + annotation;
        string amount = line.GainExact?.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture)
            ?? line.Gain?.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture)
            ?? "unknown";
        return quoteAmount
            ? $"{location}{label}{operation}{suffix}: `{amount}`"
            : $"{location}{label}{operation}{suffix} ({amount})";
    }

    private static decimal? ArchivedGrowth(float? old) =>
        old is float n && float.IsFinite(n) && decimal.TryParse(n.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? value : null;

    private static decimal? Stock(SettlementCompleteState s) => s.LiveMeasures?.Growth is { } raw
        ? raw.Stock : ArchivedGrowth(s.GrowthStock);

    private static decimal? GrowthLimit(SettlementCompleteState s) => s.LiveMeasures?.Growth is { } raw
        ? raw.Limit : ArchivedGrowth(s.GrowthLimit);

    internal static string FoodNet(SettlementCompleteState s, string format = "+0.0##;-0.0##;0.0")
    {
        decimal? n = s.LiveMeasures?.Growth is { } raw ? raw.Net : ArchivedGrowth(s.GrowthNet);
        return n?.ToString(format, System.Globalization.CultureInfo.InvariantCulture) ?? "?";
    }

    internal static string GrowthBox(SettlementCompleteState s) =>
        ConstructionQueueTiming.Amount(Stock(s)) + "/" + ConstructionQueueTiming.Amount(GrowthLimit(s));

    internal static string GrowthWrap(SettlementCompleteState s) => ConstructionQueueTiming.Amount(GrowthLimit(s));

    // The end-turn pass collects the gain and loss separately. The native aggregate
    // is a fallback when one component could not be read. Never infer it from FoodNet.
    internal static decimal? GrowthDelta(SettlementCompleteState s)
    {
        var m = s.LiveMeasures;
        if (m == null) return null;
        var raw = m.Growth;
        decimal? gain = raw == null ? ArchivedGrowth(m.GrowthGain) : raw.Gain;
        decimal? loss = raw == null ? ArchivedGrowth(m.GrowthLoss) : raw.Loss;
        if (gain.HasValue && loss.HasValue)
        {
            try { return gain + loss; }
            catch (OverflowException ex) { RecordPanelDiagnostic("growthDelta", ex); return null; }
        }
        return raw == null ? ArchivedGrowth(m.GrowthGainOrLoss) : raw.GainOrLoss;
    }

    internal static float? CollectedGrowth(SettlementCompleteState s) => (float?)GrowthDelta(s);

    internal static (int? Gain, int? Loss, string Label) GrowthForecast(SettlementCompleteState s, bool includeDeadbandDetail = true)
    {
        var observed = GrowthDelta(s);
        var rate = s.LiveMeasures == null ? ArchivedGrowth(s.GrowthNet) : observed;
        string label;
        if (observed.HasValue)
        {
            label = $", StockDelta=`{observed.Value.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture)}/t`";
            if (CityReadings.Growth(s) is decimal net)
            {
                bool deadband = observed.Value == 0m && net < 0m;
                bool curveDiffers = false;
                if (!deadband)
                {
                    try { curveDiffers = Math.Abs(observed.Value - net) >= 1m; }
                    catch (OverflowException) { curveDiffers = true; }
                }
                if (deadband && includeDeadbandDetail)
                {
                    label += " (GrowthLoss=0: mild deficit below starvation curve — stock flat, no pop loss)";
                }
                else if (curveDiffers)
                {
                    label += $" (engine growth curve from GrowthNet={net.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture)}/t)";
                }
            }
        }
        else
        {
            label = rate.HasValue ? ", stock delta unavailable (ETA assumes food balance)" : ", stock delta unavailable";
        }
        if (Stock(s) is not decimal stock || stock < 0 || GrowthLimit(s) is not decimal limit ||
            limit <= 0 || !rate.HasValue || rate == 0) return (null, null, label);
        if (rate > 0 && s.MaxPopulationGainedPerTurn == 0)
            return (null, null, label + ", population gain capped at 0 this turn");
        if (rate < 0 && s.LiveMeasures?.MaxPopulationLostPerTurn == 0)
            return (null, null, label + ", population loss capped at 0 this turn");

        // Growth wraps at the limit. Loss requires a strictly negative stock.
        try
        {
            decimal ticks = rate < 0 ? decimal.Floor(stock / -rate.Value) + 1 :
                decimal.Ceiling(Math.Max(0m, limit - stock) / rate.Value);
            if (ticks > int.MaxValue) return (null, null, label);
            int next = Math.Max(1, (int)ticks);
            return rate > 0 ? (next, null, label) : (null, next, label);
        }
        catch (OverflowException) { return (null, null, label); }
    }

    internal static bool IsActivelyLosingGrowth(SettlementCompleteState? s)
    {
        if (s == null) return false;
        if (s.LiveMeasures != null)
        {
            decimal? delta = GrowthDelta(s);
            if (delta.HasValue) return delta.Value < 0m;
            decimal? loss = s.LiveMeasures.Growth == null
                ? ArchivedGrowth(s.LiveMeasures.GrowthLoss)
                : s.LiveMeasures.Growth.Loss;
            return loss is < 0m;
        }
        return CityReadings.Growth(s) is < 0m;
    }

    internal static bool IsFoodDeficitDeadband(SettlementCompleteState? s) =>
        s?.LiveMeasures != null &&
        GrowthDelta(s) == 0m &&
        CityReadings.Growth(s) is < 0m;

    internal static string FormatGrowthAlertBadge(SettlementCompleteState s, int? lossTurns)
    {
        if (lossTurns > 0)
            return lossTurns > 25 ? $" [**FOOD DEFICIT (~{lossTurns}t)**]" : " [**STARVING / LOSING POP**]";
        if (IsFoodDeficitDeadband(s))
            return " [**FOOD DEFICIT (GrowthLoss=0: mild deficit below starvation curve — stock flat, no pop loss)**]";
        if (IsActivelyLosingGrowth(s) && s.LiveMeasures?.MaxPopulationLostPerTurn != 0)
            return " [**STARVING / LOSING POP**]";
        return string.Empty;
    }

    internal static string FormatPromptGrowthForecastTag(SettlementCompleteState s, int? growthTurns, int? starveTurns)
    {
        if (growthTurns > 0)
            return $", ~`{growthTurns}`t to next Pop";
        if (starveTurns > 0)
            return starveTurns <= 25
                ? $", **STARVING / LOSING POP** (~`{starveTurns}`t to `-1` Pop loss; wraps GrowthStock `+{GrowthWrap(s)}`)"
                : $", **FOOD DEFICIT** (~`{starveTurns}`t to `-1` Pop loss; wraps GrowthStock `+{GrowthWrap(s)}`)";
        if (IsFoodDeficitDeadband(s))
            return ", **FOOD DEFICIT (GrowthLoss=0: mild deficit below starvation curve — stock flat, no pop loss)**";
        if (IsActivelyLosingGrowth(s) && s.LiveMeasures?.MaxPopulationLostPerTurn != 0)
            return ", **STARVING / LOSING POP**";
        return string.Empty;
    }

    private static void AppendSettlementMeasures(StringBuilder sb, SettlementCompleteState s)
    {
        var m = s.LiveMeasures;
        if (m == null) return;
        var rows = new List<string>();
        void Add(string label, float? value, decimal? exact = null)
        {
            if (CityReadings.Value(exact, value) is decimal amount) rows.Add($"{label}={amount:0.###}");
        }
        void Flush(string label)
        {
            if (rows.Count > 0) sb.AppendLine("- " + label + " | " + string.Join(" | ", rows));
            rows.Clear();
        }
        Add("Growth gain", m.GrowthGain, m.Growth?.Gain);
        Add("Growth loss", m.GrowthLoss, m.Growth?.Loss);
        Add("Last growth population delta", m.LastPopulationDeltaFromGrowth);
        Add("Max population lost per turn", m.MaxPopulationLostPerTurn);
        Add("Unemployed", m.UnemployedPopulation);
        Add("Queued", m.QueuedPopulation);
        Add("Invested", m.InvestedPopulation);
        Flush("Population");
        Add("Military population share", m.MilitaryPopulationShare);
        Add("Military consumption", m.MilitaryConsumption, m.MilitaryConsumptionExact);
        Add("Total consumption", m.TotalConsumption);
        Flush("Food inputs");
        Add("Growth delta (UI fraction)", m.GrowthGainInPercent);
        if (m.NativePublicOrderGainPoints is decimal gain)
        {
            rows.Add($"Current change (points/t)={gain.ToString("G29",CultureInfo.InvariantCulture)} (engine)");
            if (m.ExactYields?.PublicOrderGainInPercent is decimal shown && shown * 100m!=gain)
                rows.Add($"UI change (fraction)={shown.ToString("G29",CultureInfo.InvariantCulture)}");
        }
        else if (m.ExactYields?.PublicOrderGainInPercent is decimal fraction)
            rows.Add($"Current change (points/t)={fraction * 100m:0.###}");
        else if (m.PublicOrderGainInPercent.HasValue) Add("Current change (points/t)", m.PublicOrderGainInPercent * 100f);
        else Add("Current change (points/t)", m.PublicOrderGain);
        Add("Minimum", m.PublicOrderMinimum);
        Add("Maximum", m.PublicOrderMaximum);
        Add("Positive trend", m.PublicOrderPositiveTrend);
        Add("Negative trend", m.PublicOrderNegativeTrend);
        Add("Territory extension instability", m.TerritoryExtensionInstability);
        Add("Stability per stationed unit (per own unit inside this settlement's territories)", m.StabilityPerStationedUnit);
        if (m.IsInCrisis.HasValue) rows.Add($"UI crisis={m.IsInCrisis.Value}");
        if (m.CrisisProgressionDelayExact.HasValue)
            rows.Add($"CrisisSpawnDelay={m.CrisisProgressionDelayExact.Value.ToString("0.###", CultureInfo.InvariantCulture)}t");
        if (m.BadEventProbabilityMultiplierExact.HasValue)
            rows.Add($"BadEventOdds×={m.BadEventProbabilityMultiplierExact.Value.ToString("0.###", CultureInfo.InvariantCulture)}");
        Flush("Public order");
        Add("State religion followers", m.FollowerCount);
        Add("Non-followers", m.NonFollowerCount);
        Add("State religion territories", m.StateReligionTerritoryCount);
        Add("Stability per non-follower", m.StabilityImpactPerNonFollower);
        Add("Faith bonus per follower", m.FaithPerFollowerBonus);
        Add("Faith produced", m.SumOfFaithInSettlement, m.SumOfFaithInSettlementExact);
        Flush("City religion");
    }

    public static string FormatBeingStolenAlert(SettlementCompleteState? s,int? expectedTurn=null)
    {
        if (s == null) return string.Empty;
        bool hasEntries = s.ActiveTerritorySteals is { Count: > 0 };
        bool centerFlag = !string.IsNullOrWhiteSpace(s.CityFlags) &&
            s.CityFlags.Contains("DistrictCenterBeingStolen", StringComparison.OrdinalIgnoreCase);
        bool active = s.IsActivelyBeingStolen == true || hasEntries || centerFlag;
        if (!active) return string.Empty;

        static string FormatStealClock(int? remaining, int? total)
        {
            if (remaining is int r)
            {
                if (r == int.MaxValue) return "permanent";
                if (r < 0) return "active annexation (remaining turns unknown)";
                if (total is int t && t >= 0 && t < int.MaxValue) return $"{r}/{t} turns left";
                return $"{r} turns left";
            }
            return "active annexation (remaining turns unknown)";
        }

        if (hasEntries)
        {
            var entries = new List<string>(s.ActiveTerritorySteals!.Count);
            var targetLocs = new List<string>(s.ActiveTerritorySteals!.Count);
            foreach (var e in s.ActiveTerritorySteals)
            {
                if (e == null) continue;
                // Keep per-target clocks separate. Only recordings lack an observation turn
                // while carrying the historical RemainingTurns value.
                string turns = e.ObservedTurn.HasValue
                    ? ArmyActionTime.Annexation(e.TurnAtStart,e.TotalTurns,e.ObservedTurn,expectedTurn)?.Display
                        ?? "active annexation (remaining turns unknown)"
                    : e.RemainingTurns.HasValue
                    ? FormatStealClock(e.RemainingTurns, e.TotalTurns)
                    : "active annexation";
                var meta = new List<string>(3);
                if (e.TerritoryIndex >= 0) meta.Add($"Terr#{e.TerritoryIndex}");
                if (e.StealerEmpireIndex is >= 0) meta.Add($"by E{e.StealerEmpireIndex.Value}");
                if (e.StealingArmyGuid > 0UL) meta.Add($"armyId={e.StealingArmyGuid}");
                entries.Add(meta.Count > 0 ? $"{turns} ({string.Join(", ", meta)})" : turns);
                var loc = new List<string>(2);
                if (e.TileIndex >= 0) loc.Add($"tile={e.TileIndex}");
                if (e.DistrictGuid is > 0UL) loc.Add($"dist={e.DistrictGuid.Value}");
                if (loc.Count > 0) targetLocs.Add(string.Join(", ", loc));
            }
            if (entries.Count > 0)
            {
                string locSuffix = targetLocs.Count > 0 ? $" [{string.Join("; ", targetLocs)}]" : string.Empty;
                return $" **[BEING STOLEN by Expansionist: {string.Join("; ", entries)}]**{locSuffix}";
            }
        }

        if (s.ActiveStealRemainingTurns.HasValue)
        {
            return $" **[BEING STOLEN by Expansionist: {FormatStealClock(s.ActiveStealRemainingTurns, s.ActiveStealTotalTurns)}]**";
        }

        return " **[BEING STOLEN by Expansionist: active annexation (remaining turns unknown)]**";
    }

    public static string FormatSettlementDepositOptionsSection(SettlementCompleteState? city, EmpireCompleteHumanView? view)
    {
        if (city?.DepositDevelopmentOptions is not { Count: > 0 } rows) return string.Empty;
        var sb = new StringBuilder(rows.Count * 160);
        if (ActionAvailabilityEvaluator.DirectDepositAvailable(view,city)==false && rows.Any(d=>d?.PurchaseChecks!=null))
            sb.AppendLine($"- **Deposit Development** · {rows.Count} sites · cityId={city.SettlementGuid} · No direct buyout confirmed here.");
        else
            sb.AppendLine($"- **Deposit Development** · {rows.Count} options · `develop_deposit(op=\"buyout\", cityId=\"{city.SettlementGuid}\", item, currency, x, y)` or `city_queue` for Cities:");
        foreach (var d in rows)
        {
            if (d == null) continue;
            sb.AppendLine("  - " + FormatRichDepositRow(city, d, view));
        }
        return sb.ToString().TrimEnd();
    }

    internal static string FormatRichDepositRow(SettlementCompleteState city, DepositDevelopmentOptionDto d, EmpireCompleteHumanView? view = null)
    {
        static string YesNo(bool value) => value ? "yes" : "no";
        static string Cost(decimal? exact, float? raw) =>
            exact.HasValue ? exact.Value.ToString("G29", CultureInfo.InvariantCulture)
            : (raw is >= 0f && float.IsFinite(raw.Value) ? raw.Value.ToString("R", CultureInfo.InvariantCulture) : string.Empty);

        string xy = d.Row >= 0 && d.Column >= 0 ? $"({d.Column},{d.Row})" : $"tile#{d.TileIndex}";
        string resTitle = !string.IsNullOrWhiteSpace(d.LocalizedResourceName)
            ? d.LocalizedResourceName.Trim()
            : (!string.IsNullOrWhiteSpace(d.ResourceName) ? d.ResourceName.Trim() : "UnknownResource");
        var resMeta = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(d.NormalizedResourceId) &&
            !string.Equals(d.NormalizedResourceId, resTitle, StringComparison.OrdinalIgnoreCase))
            resMeta.Add(d.NormalizedResourceId.Trim());
        if (!string.IsNullOrWhiteSpace(d.ResourceName) &&
            !string.Equals(d.ResourceName, resTitle, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(d.ResourceName, d.NormalizedResourceId, StringComparison.OrdinalIgnoreCase))
            resMeta.Add(d.ResourceName.Trim());
        if (d.IsStrategic.HasValue) resMeta.Add(d.IsStrategic.Value ? "Strategic" : "Luxury");
        string resLabel = resMeta.Count > 0 ? $"{resTitle} [{string.Join(", ", resMeta)}]" : resTitle;

        string extDef = d.ExtractorDefinitionName?.Trim() ?? string.Empty;
        string extLoc = d.ExtractorLocalizedName?.Trim() ?? string.Empty;
        string extLabel = !string.IsNullOrEmpty(extLoc) && !string.Equals(extLoc, extDef, StringComparison.OrdinalIgnoreCase) && extDef.Length > 0
            ? $"{extLoc} (`{extDef}`)"
            : (extDef.Length > 0 ? $"`{extDef}`" : (extLoc.Length > 0 ? extLoc : "ExtractorUnknown"));

        if (d.AlreadyExtracted == true)
        {
            if(InactiveExtraction.Label(view,city,d) is {} inactive)return $"{xy} {resLabel} · {extLabel} · {inactive}";
            string legacy=ActionAvailabilityEvaluator.LegacyDepositLabels(view) && d.DepositIndex>=0
                ? $" (depositId={d.DepositIndex})" : "";
            return $"{xy} {resLabel} · {BuiltDeposit.Label(view,city,d,extLabel)} · ALREADY EXTRACTED{legacy}";
        }

        bool capturedCity = OccupationReading.Captured(city);
        var parts = new List<string>(11)
        {
            $"{xy} {resLabel} · {extLabel} · {ActionAvailabilityEvaluator.FormatDepositDevelopmentStatus(d, city)}"
        };
        if (capturedCity)
            parts.Add($"cityChannel=blocked[CapturedCity], IsAbleToProduce={(city.IsAbleToProduce ? "yes" : "no")}");

        if (d.ExtractionUnlocked==false)
        {
            string unlockHint=view==null ? string.Empty : FormatDepositUnlockTechHint(view,d);
            parts.Add($"BlockReason=`ExtractionLocked`{unlockHint}");
        }
        if (!string.IsNullOrWhiteSpace(d.FailureFlags) &&
            !string.Equals(d.FailureFlags.Trim(), "None", StringComparison.OrdinalIgnoreCase))
            parts.Add($"FailureFlags=`{d.FailureFlags.Trim()}`");
        if (!string.IsNullOrWhiteSpace(d.FullFailureFlags) &&
            !string.Equals(d.FullFailureFlags.Trim(), "None", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(d.FullFailureFlags.Trim(), d.FailureFlags?.Trim(), StringComparison.OrdinalIgnoreCase))
            parts.Add($"FullFlags=`{d.FullFailureFlags.Trim()}`");
        if (!string.IsNullOrWhiteSpace(d.PlacementFailureFlags) &&
            !string.Equals(d.PlacementFailureFlags.Trim(), "None", StringComparison.OrdinalIgnoreCase))
            parts.Add($"PlacementFlags=`{d.PlacementFailureFlags.Trim()}`");

        if (d.CatalogMatchCount > 1 || d.SimulationCatalogMatchCount > 1)
            parts.Add($"multiple catalog entries (snapshot={d.CatalogMatchCount?.ToString(CultureInfo.InvariantCulture) ?? "?"}, sim={d.SimulationCatalogMatchCount?.ToString(CultureInfo.InvariantCulture) ?? "?"})");

        var currencies = new List<string>(3);
        var permission = DepositPermission.Read(city,d);
        if (city.Status is "Camp" or "BeingSettled" or "Evolving")
            parts.Add($"{city.Status} has no city production queue. Only allowed currencies can be used, even when another quote is affordable.");
        string moneyTotal = Cost(d.MoneyTotalExact, d.MoneyTotalCost);
        string moneyInstant = Cost(null, d.MoneyInstantCost);
        if (permission.Money.HasValue || moneyTotal.Length > 0 || d.CanAffordMoney.HasValue ||
            moneyInstant.Length > 0 || d.CanAffordMoneyInstant.HasValue)
        {
            var mParts = new List<string>(4);
            if (permission.Money.HasValue) mParts.Add(capturedCity ? $"cityChannel=blocked[CapturedCity], nativeDepositQuote={YesNo(d.PurchaseChecks?.MoneyOrder ?? d.CanBuyWithMoney ?? permission.Money.Value)}" : $"allowed={YesNo(permission.Money.Value)}");
            if (moneyTotal.Length > 0) mParts.Add($"total={moneyTotal}");
            if (d.CanAffordMoney.HasValue) mParts.Add($"afford={YesNo(d.CanAffordMoney.Value)}");
            if (moneyInstant.Length > 0) mParts.Add($"instant={moneyInstant}");
            if (d.CanAffordMoneyInstant.HasValue) mParts.Add($"affordInstant={YesNo(d.CanAffordMoneyInstant.Value)}");
            currencies.Add("Money(" + string.Join(", ", mParts) + ")");
        }

        string infTotal = Cost(d.InfluenceTotalExact, d.InfluenceTotalCost);
        if (permission.Influence.HasValue || infTotal.Length > 0 || d.CanAffordInfluence.HasValue)
        {
            var iParts = new List<string>(3);
            if (permission.Influence.HasValue) iParts.Add($"allowed={YesNo(permission.Influence.Value)}");
            if (infTotal.Length > 0) iParts.Add($"total={infTotal}");
            if (d.CanAffordInfluence.HasValue) iParts.Add($"afford={YesNo(d.CanAffordInfluence.Value)}");
            currencies.Add("Influence(" + string.Join(", ", iParts) + ")");
        }

        string popCost = Cost(null, d.PopulationCost);
        if (permission.Population.HasValue || popCost.Length > 0 || d.CanAffordPopulation.HasValue)
        {
            var pParts = new List<string>(3);
            if (permission.Population.HasValue) pParts.Add(capturedCity ? $"cityChannel=blocked[CapturedCity], nativeDepositQuote={YesNo(d.PurchaseChecks?.PopulationOrder ?? d.CanBuyWithPopulation ?? permission.Population.Value)}" : $"allowed={YesNo(permission.Population.Value)}");
            if (popCost.Length > 0) pParts.Add($"cost={popCost}");
            if (d.CanAffordPopulation.HasValue) pParts.Add($"afford={YesNo(d.CanAffordPopulation.Value)}");
            currencies.Add("Population(" + string.Join(", ", pParts) + ")");
        }
        if (currencies.Count > 0)
            parts.Add("Buyout: " + string.Join("; ", currencies));

        var meta = new List<string>(5);
        if (ActionAvailabilityEvaluator.LegacyDepositLabels(view) && d.DepositIndex >= 0) meta.Add($"depositId={d.DepositIndex}");
        if (d.ExtractionUnlocked.HasValue) meta.Add($"unlocked={YesNo(d.ExtractionUnlocked.Value)}");
        if (d.IsAvailable.HasValue) meta.Add($"available={YesNo(d.IsAvailable.Value)}");
        if (d.IsPlacementValid.HasValue) meta.Add($"placement={YesNo(d.IsPlacementValid.Value)}");
        if (string.Equals(city.Status, "City", StringComparison.OrdinalIgnoreCase) && d.IsInSettlementCatalog == true)
        {
            var prod = ActionAvailabilityEvaluator.TryFindCityExtractorProductionCost(city, d.ExtractorDefinitionName);
            if (prod.HasValue) meta.Add($"queueProd={prod.Value.ToString("R", CultureInfo.InvariantCulture)}");
        }
        if (meta.Count > 0) parts.Add(string.Join(", ", meta));

        foreach (var action in ActionAvailabilityEvaluator.DepositChoices(view,city,d))
            parts.Add($"Action: `{action}`");

        return string.Join(" | ", parts);
    }

    private static string FormatDepositUnlockTechHint(EmpireCompleteHumanView view, DepositDevelopmentOptionDto d)
    {
        EmpireResourceStateDto? matchedResource = null;
        if (view.Economy?.Resources != null)
        {
            string normFromDto = !string.IsNullOrWhiteSpace(d.NormalizedResourceId)
                ? d.NormalizedResourceId.Trim()
                : (!string.IsNullOrWhiteSpace(d.ResourceName)
                    ? OfficialEnglishLocalization.NormalizeInternalResourceId(d.ResourceName.Trim())
                    : string.Empty);
            if (normFromDto.Length > 0)
            {
                var resMatches = view.Economy.Resources
                    .Where(r => r != null && !string.IsNullOrWhiteSpace(r.Name) &&
                                (string.Equals(OfficialEnglishLocalization.NormalizeInternalResourceId(r.Name), normFromDto, StringComparison.OrdinalIgnoreCase) ||
                                 (!string.IsNullOrWhiteSpace(d.ResourceName) &&
                                  string.Equals(r.Name.Trim(), d.ResourceName.Trim(), StringComparison.OrdinalIgnoreCase))))
                    .Take(2)
                    .ToList();
                if (resMatches.Count == 1) matchedResource = resMatches[0];
            }
        }

        string extDef = d.ExtractorDefinitionName?.Trim() ?? string.Empty;
        TechnologyNodeDto? tech = (extDef.Length > 0 || matchedResource != null)
            ? PlayerUnlockFacts.Extractor(view, extDef, matchedResource)
            : null;
        if (tech == null && extDef.Length > 0 && view.Technology?.AllTechnologies is { Count: > 0 } allTechs)
        {
            var byConstructible = allTechs
                .Where(t => t?.UnlockedConstructibles != null &&
                            t.UnlockedConstructibles.Any(k => string.Equals(k, extDef, StringComparison.OrdinalIgnoreCase)))
                .Take(2)
                .ToList();
            if (byConstructible.Count == 1)
                tech = byConstructible[0];
        }
        if (tech == null || string.IsNullOrWhiteSpace(tech.DefinitionName))
            return string.Empty;

        string techDef = tech.DefinitionName.Trim();
        string techTitle = OfficialEnglishLocalization.ResolveOfficialTitle(techDef, tech.LocalizedName) ?? techDef;
        string techDisplay = string.Equals(techTitle, techDef, StringComparison.OrdinalIgnoreCase)
            ? techDef
            : $"{techTitle} [{techDef}]";

        string etaTag = FormatUnlockTechQueueEtaTag(view, tech, techDef);
        return $" (needs {techDisplay}, {etaTag})";
    }

    private static string FormatUnlockTechQueueEtaTag(EmpireCompleteHumanView view, TechnologyNodeDto tech, string techDef)
    {
        if (!ResearchQueueTiming.Observed(view))return "queue unobserved";
        var techState = view.Technology;
        var queue = techState?.Queue;
        QueuedTechnologyDto? queuedRow = queue?.FirstOrDefault(q =>
            q != null && string.Equals(q.DefinitionName, techDef, StringComparison.OrdinalIgnoreCase));
        bool? listed = techState != null ? ResearchQueueTiming.Listed(view, tech) : null;

        // GetNumberOfRemainingResearchTurn already charges the same current
        // research stock to each item. Adding such values counts stock twice.
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19))
        {
            if (listed==false && queuedRow==null)return "not queued";
            if (listed!=true || queuedRow==null || queuedRow.DefinitionName!=techDef ||
                queue!.Count(q=>q!=null && q.DefinitionName==techDef)!=1)return "queue unobserved";
            return "queued, "+ResearchQueueTiming.Label(view,queuedRow);
        }

        if (queuedRow != null)
        {
            long? cumulativeTurns = 0;
            bool canSum = true;
            foreach (var row in queue!.Where(q => q != null).OrderBy(q => q.QueueIndex))
            {
                int? stepTurns = ResearchQueueTiming.Turns(view, row);
                if (!stepTurns.HasValue)
                    canSum = false;
                else if (canSum)
                    cumulativeTurns += stepTurns.Value;
                if (ReferenceEquals(row, queuedRow))
                    break;
            }
            if (canSum && cumulativeTurns.HasValue)
                return $"queued ETA ~{cumulativeTurns.Value.ToString(CultureInfo.InvariantCulture)}t";

            int? ownTurns = ResearchQueueTiming.Turns(view, queuedRow);
            if (ownTurns.HasValue)
                return $"queued ETA ~{ownTurns.Value.ToString(CultureInfo.InvariantCulture)}t";
            if (ResearchQueueTiming.NodeEta(view,tech) is string nodeEta)
                return $"queued ({nodeEta})";
            if (queuedRow.TurnsRemainingEstimate is float est && float.IsFinite(est) && est >= 0f && est < int.MaxValue)
                return $"queued ETA ~{Math.Ceiling(est).ToString("0", CultureInfo.InvariantCulture)}t";
            return "queued, ETA unavailable";
        }

        if (listed == true)
        {
            if (ResearchQueueTiming.NodeEta(view,tech) is string nodeEta)
                return $"queued ({nodeEta})";
            int? estTurns = ConstructionDuration.EstimateExact(
                ResearchQueueTiming.Cost(tech),
                ResearchQueueTiming.Invested(tech),
                ResearchQueueTiming.Rate(view));
            if (estTurns.HasValue)
                return $"queued ETA ~{estTurns.Value.ToString(CultureInfo.InvariantCulture)}t";
            return "queued, ETA unavailable";
        }

        return "not queued";
    }

    /// <summary>
    /// IL-verified: <c>PollutionManager.IsPollutionDisabled</c> only disables the EndGame trigger (30,000);
    /// Atmosphere Pollution Tiers (<c>Low Pollution</c>, <c>High Pollution</c>, top-polluter Fame bonus)
    /// remain active whenever world pollution has started or atmosphere tiers are populated.
    /// </summary>
    public static bool IsAtmospherePollutionActive(ClimateAndTimelineDto? climate) =>
        climate != null &&
        (climate.HasWorldPollutionStarted == true ||
         climate.AtmospherePollutionTiers is { Count: > 0 });

    internal static bool IsLateSocietySeatMatched(EmpireCompleteHumanView? view)
    {
        var late = view?.LateSocietyEconomy;
        if (late == null) return false;
        return !late.ViewerEmpireIndex.HasValue || view!.Meta == null || view.Meta.EmpireIndex < 0 ||
               late.ViewerEmpireIndex.Value == view.Meta.EmpireIndex;
    }

    /// <summary>
    /// True when the match disabled the Pollution EndGame trigger (<c>PollutionEnabled==false</c> or
    /// <c>IsPollutionDisabled==true</c>) while Atmosphere Pollution Tiers remain active.
    /// </summary>
    public static bool IsPollutionEndGameDisabledWithActiveAtmosphere(EmpireCompleteHumanView? view)
    {
        if (view == null || !IsLateSocietySeatMatched(view)) return false;
        var climate = view.LateSocietyEconomy?.ClimateAndTimeline;
        if (!IsAtmospherePollutionActive(climate)) return false;
        return view.Economy?.PollutionEnabled == false || climate?.IsPollutionDisabled == true;
    }

    /// <summary>
    /// Returns true only when pollution is completely disabled in the match (EndGame trigger disabled AND
    /// Atmosphere Pollution Tiers are not active). When Atmosphere Pollution Tiers are active, per-city and
    /// district pollution deltas remain gameplay-relevant and return false.
    /// </summary>
    public static bool IsPollutionDisabledInMatch(EmpireCompleteHumanView? view)
    {
        if (view == null) return false;
        bool seatOk = IsLateSocietySeatMatched(view);
        var climate = seatOk ? view.LateSocietyEconomy?.ClimateAndTimeline : null;
        if (IsAtmospherePollutionActive(climate)) return false;
        if (view.Economy?.PollutionEnabled == false) return true;
        if (climate?.IsPollutionDisabled == true) return true;
        return false;
    }

    internal static string FormatSummaryMilitaryFoodTag(SettlementCompleteState? s)
    {
        if (s?.LiveMeasures == null) return string.Empty;
        decimal? mil = CityReadings.Value(s.LiveMeasures.MilitaryConsumptionExact, s.LiveMeasures.MilitaryConsumption);
        if (mil is not decimal amount || amount <= 0m) return string.Empty;
        return $" [MilFood=-{amount.ToString("0.###", CultureInfo.InvariantCulture)}]";
    }

    /// <summary>
    /// Batch 1 (P0-A) T5/T7 + Round 11C: compact live-District alert (InactiveFlags / HealthRatio / FortificationLevel)
    /// for the cities panel. Returns empty when every built Extension is healthy, active, and unfortified.
    /// Damaged, inactive, or non-baseline extensions are always printed individually; when >= 4 healthy active
    /// extensions share an identical FortificationLevel, they collapse into one concise summary token.
    /// </summary>
    public static string FormatDistrictStatusAlertLine(SettlementCompleteState? city)
    {
        if (city?.Districts == null || city.Districts.Count == 0) return string.Empty;
        var individualParts = new List<string>();
        var healthyFortGroups = new SortedDictionary<int, List<DistrictCompleteState>>();

        foreach (var d in city.Districts)
        {
            if (d == null || !string.Equals(d.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase)) continue;
            bool hasInactive = !string.IsNullOrWhiteSpace(d.InactiveFlags) &&
                !d.InactiveFlags.Equals("None", StringComparison.OrdinalIgnoreCase);
            bool isDamaged = d.HealthRatio is float hr && float.IsFinite(hr) && hr >= 0f && hr < 0.999f;
            bool isRansackDamaged = d.RansackHealthRatio is float rhr && float.IsFinite(rhr) && rhr >= 0f && rhr < 0.999f;
            bool isNonBaselineStatus = !string.IsNullOrWhiteSpace(d.Status) &&
                !d.Status.Equals("None", StringComparison.OrdinalIgnoreCase) &&
                !d.Status.Equals("Normal", StringComparison.OrdinalIgnoreCase) &&
                !d.Status.Equals("Built", StringComparison.OrdinalIgnoreCase);
            int? fortLevel = d.FortificationLevel is int fl && fl > 0 ? fl : (int?)null;

            if (!hasInactive && !isDamaged && !isRansackDamaged && !fortLevel.HasValue) continue;

            if (!hasInactive && !isDamaged && !isRansackDamaged && !isNonBaselineStatus && fortLevel.HasValue)
            {
                if (!healthyFortGroups.TryGetValue(fortLevel.Value, out var bucket))
                {
                    bucket = new List<DistrictCompleteState>();
                    healthyFortGroups[fortLevel.Value] = bucket;
                }
                bucket.Add(d);
                continue;
            }

            individualParts.Add(FormatSingleDistrictStatusAlert(d, hasInactive, isDamaged, isRansackDamaged, isNonBaselineStatus, fortLevel));
        }

        var parts = new List<string>(individualParts.Count + healthyFortGroups.Count);
        parts.AddRange(individualParts);
        int totalExtensions = 0;
        int totalFortifiedExtensions = 0;
        foreach (var d in city.Districts)
        {
            if (d == null || !string.Equals(d.DistrictType, "Extension", StringComparison.OrdinalIgnoreCase)) continue;
            totalExtensions++;
            if (d.FortificationLevel is int flAll && flAll > 0) totalFortifiedExtensions++;
        }

        foreach (var kv in healthyFortGroups)
        {
            int level = kv.Key;
            var group = kv.Value;
            if (group.Count >= 4)
            {
                bool allObservedFullHp = group.All(d => d.HealthRatio is float h && float.IsFinite(h) && h >= 0.999f);
                string hpTag = allObservedFullHp ? " (100% HP)" : string.Empty;
                string countPrefix = totalExtensions > 0 && totalFortifiedExtensions < totalExtensions
                    ? $"{group.Count.ToString(CultureInfo.InvariantCulture)}/{totalExtensions.ToString(CultureInfo.InvariantCulture)}"
                    : group.Count.ToString(CultureInfo.InvariantCulture);
                parts.Add($"{countPrefix} healthy extensions at FortificationLevel={level.ToString(CultureInfo.InvariantCulture)}{hpTag}");
            }
            else
            {
                foreach (var d in group)
                {
                    parts.Add(FormatSingleDistrictStatusAlert(d, false, false, false, false, level));
                }
            }
        }

        return parts.Count == 0
            ? string.Empty
            : "- **District Live Status Alerts (engine L1: InactiveFlags / HealthRatio / FortificationLevel)**: " + string.Join(" | ", parts);
    }

    private static readonly PropertyInfo? EstimatedRansackDamageProperty =
        typeof(DistrictCompleteState).GetProperty("EstimatedRansackDamagePerTurn", BindingFlags.Public | BindingFlags.Instance);

    internal static decimal? ReadEstimatedRansackDamagePerTurn(object? target)
    {
        if (target == null) return null;
        PropertyInfo? prop = target.GetType() == typeof(DistrictCompleteState)
            ? EstimatedRansackDamageProperty
            : target.GetType().GetProperty("EstimatedRansackDamagePerTurn", BindingFlags.Public | BindingFlags.Instance);
        if (prop == null || !prop.CanRead || prop.GetIndexParameters().Length != 0) return null;
        object? raw = prop.GetValue(target);
        if (raw is float f && float.IsFinite(f) && f >= 0f && f <= 1e18f) return (decimal)f;
        if (raw is double dbl && double.IsFinite(dbl) && dbl >= 0d && dbl <= 1e18d) return (decimal)dbl;
        if (raw is decimal dec && dec >= 0m) return dec;
        return null;
    }

    internal static string FormatRansackHealthAlert(float ransackHealthRatio, decimal? estimatedRansackDamagePerTurn)
    {
        string ratioText = $"RansackHealthRatio=`{(ransackHealthRatio * 100f).ToString("F0", CultureInfo.InvariantCulture)}%`";
        return estimatedRansackDamagePerTurn is decimal dmg && dmg >= 0m
            ? $"{ratioText} (EstimatedRansackDamagePerTurn=`{dmg.ToString("0.###", CultureInfo.InvariantCulture)}/t`)"
            : ratioText;
    }

    private static string FormatSingleDistrictStatusAlert(
        DistrictCompleteState d,
        bool hasInactive,
        bool isDamaged,
        bool isRansackDamaged,
        bool isNonBaselineStatus,
        int? fortLevel)
    {
        var attrs = new List<string>(5);
        if (hasInactive)
            attrs.Add($"InactiveFlags=`{d.InactiveFlags}`");
        if (isNonBaselineStatus)
            attrs.Add($"Status=`{d.Status}`");
        if (isDamaged && d.HealthRatio.HasValue)
            attrs.Add($"HealthRatio=`{(d.HealthRatio.Value * 100f).ToString("F0", CultureInfo.InvariantCulture)}%`");
        if (isRansackDamaged && d.RansackHealthRatio.HasValue)
            attrs.Add(FormatRansackHealthAlert(d.RansackHealthRatio.Value, ReadEstimatedRansackDamagePerTurn(d)));
        if (fortLevel.HasValue)
            attrs.Add($"FortificationLevel=`{fortLevel.Value.ToString(CultureInfo.InvariantCulture)}`");
        string label = OfficialEnglishLocalization.FormatDefinitionLabel(d.LocalizedName, d.DefinitionName);
        return $"({d.Column},{d.Row}) {label}: {string.Join(", ", attrs)}";
    }

    public static string? ResolveTagEmpireMajorUpkeepAnnotation(
        PropertyBreakdownLineDto? line,
        decimal? standingArmyUpkeep,
        decimal? foreignTradeUpkeep)
    {
        if (line == null || line.BaseValueCode.HasValue) return null;
        if (!string.Equals(line.DescriptorName, "Tag_Empire_Major", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(line.Label?.Trim(), "Tag_Empire_Major", StringComparison.OrdinalIgnoreCase))
            return null;
        if (!string.IsNullOrEmpty(line.Operation) &&
            !string.Equals(line.Operation, "Add", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(line.Operation, "Sub", StringComparison.OrdinalIgnoreCase))
            return null;
        if (ModifierGain(line) is not decimal gain || gain >= 0m)
            return null;

        decimal armyMag = standingArmyUpkeep is decimal sa && sa != 0m && sa != decimal.MinValue ? Math.Abs(sa) : 0m;
        decimal tradeMag = foreignTradeUpkeep is decimal ft && ft > 0m ? ft : 0m;
        if (armyMag == 0m && tradeMag == 0m) return null;

        const decimal tol = 0.01m;
        decimal dArmy = decimal.MaxValue;
        decimal dCombined = decimal.MaxValue;
        decimal dTrade = decimal.MaxValue;
        try
        {
            if (armyMag > 0m) dArmy = Math.Abs(gain + armyMag);
            if (tradeMag > 0m) dTrade = Math.Abs(gain + tradeMag);
            if (armyMag > 0m && tradeMag > 0m) dCombined = Math.Abs(gain + (armyMag + tradeMag));
        }
        catch (OverflowException ex) { RecordPanelDiagnostic("upkeepAnnot", ex); return null; }

        if (dArmy <= tol && dArmy <= dCombined)
            return "(StandingArmyUpkeep)";
        if (dCombined <= tol && dCombined < dTrade)
            return "(StandingArmy+TradeUpkeep)";
        if (dTrade <= tol && (armyMag == 0m || Math.Abs(tradeMag - armyMag) > tol))
            return "(ForeignTradeUpkeep)";
        return null;
    }

    internal static string FormatMoneyBreakdownLine(
        PropertyBreakdownLineDto line,
        decimal? standingArmyUpkeep = null,
        decimal? foreignTradeUpkeep = null)
    {
        string? annotation = ResolveTagEmpireMajorUpkeepAnnotation(line, standingArmyUpkeep, foreignTradeUpkeep);
        return FormatNativeLineCore(line, quoteAmount: true, annotation: annotation);
    }

    public static string FormatCollapsedZeroValueModifiers(
        List<PropertyBreakdownLineDto>? zeros,
        List<PropertyBreakdownLineDto>? nonZeros = null)
    {
        var validZeros = zeros?.Where(z => z != null).ToList();
        if (validZeros == null || validZeros.Count == 0) return string.Empty;

        static (string Loc, string Label, string Op) BaseKey(PropertyBreakdownLineDto line)
        {
            string location = line.TerritoryIndex is int t ? $"Terr#{t} " : string.Empty;
            string label = line.BaseValueCode.HasValue
                ? LateTelemetryInlineSummaries.CleanNativeMarkup(line.Label)
                : FormatBreakdownModifierLabel(line.Label);
            string op = string.IsNullOrEmpty(line.Operation) ? string.Empty : line.Operation;
            return (location, label, op);
        }

        var nonZeroBaseKeys = new HashSet<(string Loc, string Label, string Op)>();
        if (nonZeros != null)
        {
            foreach (var nz in nonZeros)
            {
                if (nz != null) nonZeroBaseKeys.Add(BaseKey(nz));
            }
        }

        var zeroSourcesByBaseKey = new Dictionary<(string Loc, string Label, string Op), HashSet<string>>();
        foreach (var z in validZeros)
        {
            string src = z.SourceType?.Trim() ?? string.Empty;
            if (src.Length == 0) continue;
            var bk = BaseKey(z);
            if (!zeroSourcesByBaseKey.TryGetValue(bk, out var sources))
            {
                sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                zeroSourcesByBaseKey[bk] = sources;
            }
            sources.Add(src);
        }

        string ZeroGroupKey(PropertyBreakdownLineDto line)
        {
            var bk = BaseKey(line);
            bool disambiguate = nonZeroBaseKeys.Contains(bk) ||
                (zeroSourcesByBaseKey.TryGetValue(bk, out var sources) && sources.Count >= 2);
            string src = disambiguate ? (line.SourceType?.Trim() ?? string.Empty) : string.Empty;
            string bracket = (src.Length > 0, bk.Op.Length > 0) switch
            {
                (true, true) => $" [{src}, {bk.Op}]",
                (true, false) => $" [{src}]",
                (false, true) => $" [{bk.Op}]",
                _ => string.Empty
            };
            return $"{bk.Loc}{bk.Label}{bracket}";
        }

        var groupedZeros = validZeros
            .GroupBy(ZeroGroupKey, StringComparer.Ordinal)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.Count() > 1 ? $"{g.Key} (x{g.Count()})" : g.Key)
            .ToList();
        return $"Zero-value modifiers ({validZeros.Count}): " + string.Join(", ", groupedZeros);
    }

    public static string? FormatOwnExtractedDepositsSummary(EconomyAndResourcesState? economy)
    {
        if (economy == null) return null;
        if (economy.ExtractedStrategicsCount < 0 && economy.ExtractedLuxuriesCount < 0) return null;
        if (economy.ExtractedStrategicsCount <= 0 && economy.ExtractedLuxuriesCount <= 0 &&
            (economy.Resources == null || economy.Resources.Count == 0))
            return null;

        string strat = economy.ExtractedStrategicsCount >= 0
            ? economy.ExtractedStrategicsCount.ToString(CultureInfo.InvariantCulture)
            : "unknown";
        string lux = economy.ExtractedLuxuriesCount >= 0
            ? economy.ExtractedLuxuriesCount.ToString(CultureInfo.InvariantCulture)
            : "unknown";
        return $"- **Own Extracted Deposits**: Strategic=`{strat}`, Luxury=`{lux}` *(distinct from pooled `TotalAccess`, which also includes foreign trade & Liege/Vassal sharing)*";
    }
}
