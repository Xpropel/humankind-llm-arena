using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class ActionAvailabilityEvaluator
{
    // =========================================================================
    // Batch 2 (P0-B): DTO-driven deposit diagnostics + excluded-tool reason summary.
    // These are pure read-only projections of the Bridge DTO (viewer-own data only) shared by
    // ActionAvailabilityEvaluator gates, the map lenses and Prompt/Panel renderers.
    // =========================================================================

    public static (bool AnyDiagnostics,bool AnyReady,string ReadyReason,string BlockedReason)
        EvaluateDepositDevelopmentDiagnostics(EmpireCompleteHumanView? view,bool forMerchant)
    {
        var pairs=view?.Settlements?.SelectMany(s=>(s.DepositDevelopmentOptions??new()).Select(d=>(City:s,Opt:d))).ToList();
        if (pairs is not { Count:>0 })return (false,false,"","");
        if (forMerchant && view!=null && HasActionableMerchantPowerInvestorDeposit(view))
            return (true,true,"MerchantPowerInvestorDepositReady","");
        int ready=pairs.Count(p=>PurchaseReady(p.Opt,p.City));
        return ready>0?(true,true,$"DepositDiagnosticsReady(READY={ready}/{pairs.Count})",""):
            (true,false,"",$"No confirmed deposit purchase ({SummarizeDepositBlockReasons(pairs.Select(p=>((SettlementCompleteState?)p.City, p.Opt)))})");
    }

    /// <summary>
    /// Compact machine-readable blocker histogram over deposit diagnostics, e.g.
    /// <c>"TechLocked=2, InsufficientInfluence=1"</c>; empty when no row carries a blocker.
    /// </summary>
    public static string SummarizeDepositBlockReasons(IEnumerable<DepositDevelopmentOptionDto>? options, int maxReasons = 3) =>
        SummarizeDepositBlockReasons((options ?? Enumerable.Empty<DepositDevelopmentOptionDto>()).Select(d => ((SettlementCompleteState?)null, d)), maxReasons);

    public static string SummarizeDepositBlockReasons(IEnumerable<(SettlementCompleteState? City, DepositDevelopmentOptionDto Opt)>? pairs, int maxReasons = 3)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (city, d) in pairs ?? Enumerable.Empty<(SettlementCompleteState?, DepositDevelopmentOptionDto)>())
        {
            if (d == null || PurchaseReady(d, city))
                continue; // READY rows are not blockers
            string key = IsArchivedDeposit(d) && !string.IsNullOrWhiteSpace(d.BlockReason)
                ? d.BlockReason.Trim()
                : (d.AlreadyExtracted==true
                    ? "AlreadyExtracted"
                    : (city != null && OccupationReading.Captured(city) && (d.CanBuyWithMoney == true || d.CanBuyWithPopulation == true)
                        ? "CapturedCity"
                    : (!string.IsNullOrWhiteSpace(d.FullFailureFlags) && !d.FullFailureFlags.Equals("None", StringComparison.OrdinalIgnoreCase)
                        ? "EngineFlags=" + ShortenAvailabilityText(d.FullFailureFlags, 44)
                        : "DiagnosticsUnavailable")));
            counts[key] = counts.TryGetValue(key, out int n) ? n + 1 : 1;
        }
        if (counts.Count == 0)
            return string.Empty;
        int limit = Math.Max(1, maxReasons);
        var ordered = counts
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
        string joined = string.Join(", ", ordered.Take(limit).Select(kv => $"{kv.Key}={kv.Value}"));
        return ordered.Count > limit
            ? $"{joined} (+{ordered.Count - limit} more; use view_panel(tab=\"economy\"))"
            : joined;
    }

    /// <summary>
    /// One-row status for a deposit diagnostic row: READY / LOCKED(reason[flags]) /
    /// ALREADY EXTRACTED / UNKNOWN. Shared by map/prompt/panel renderers so the vocabulary stays identical.
    /// </summary>
    public static string FormatDepositDevelopmentStatus(DepositDevelopmentOptionDto? d) =>
        FormatDepositDevelopmentStatus(d, null);

    public static string FormatDepositDevelopmentStatus(DepositDevelopmentOptionDto? d, SettlementCompleteState? city)
    {
        if (d == null)
            return "UNKNOWN";
        if (PurchaseReady(d, city))
            return "READY";
        if (d.AlreadyExtracted==true)
            return "ALREADY EXTRACTED";
        bool capturedBlocked = city != null && OccupationReading.Captured(city) &&
            (d.CanBuyWithMoney == true || d.CanBuyWithPopulation == true);
        var payment=DepositPermission.Read(city,d);
        if (!capturedBlocked && (!IsArchivedDeposit(d) || string.IsNullOrWhiteSpace(d.BlockReason)) &&
            (!payment.Money.HasValue || !payment.Influence.HasValue || !payment.Population.HasValue))return "UNKNOWN";
        string reason = IsArchivedDeposit(d) && !string.IsNullOrWhiteSpace(d.BlockReason) ? d.BlockReason.Trim() : "LOCKED";
        var details = new List<string>(4);
        if (capturedBlocked)
            details.Add("CapturedCity");
        if (city?.Status is "Camp" or "BeingSettled" or "Evolving")
            details.Add("Status="+city.Status);
        if ((payment.Money==true && d.CanAffordMoney==false) ||
            (payment.Influence==true && (d.CanAffordInfluence==false || d.CanAffordMoneyInstant==false)) ||
            (payment.Population==true && d.CanAffordPopulation==false))
            details.Add("InsufficientFunds");
        if (!string.IsNullOrWhiteSpace(d.FullFailureFlags) && !d.FullFailureFlags.Equals("None", StringComparison.OrdinalIgnoreCase))
            details.Add("Flags=" + ShortenAvailabilityText(d.FullFailureFlags, 64));
        if (!string.IsNullOrWhiteSpace(d.PlacementFailureFlags) && !d.PlacementFailureFlags.Equals("None", StringComparison.OrdinalIgnoreCase))
            details.Add("Placement=" + ShortenAvailabilityText(d.PlacementFailureFlags, 48));
        return details.Count > 0 ? $"{reason}[{string.Join("; ", details)}]" : reason;
    }

    /// <summary>
    /// Compact aggregate of own-army engine heal/upgrade failure flags
    /// (<c>ArmyActionFailureFlags</c> names; empty = no engine flags exposed).
    /// </summary>
    public static string SummarizeArmyMaintenanceBlockFlags(IEnumerable<ArmyCompleteState>? ownArmies, int maxEntries = 2)
    {
        var parts = new List<string>();
        foreach (var a in ownArmies ?? Enumerable.Empty<ArmyCompleteState>())
        {
            if (a == null) continue;
            if (!IsNoneFlags(a.HealFailureFlags) && !EnginePanelInspector.IsBridgeBrokenHealDiag(a))
                parts.Add($"Heal[A{a.ArmyGuid}]={ShortenAvailabilityText(a.HealFailureFlags, 56)}");
            if (!IsNoneFlags(a.UpgradeFailureFlags) && !EnginePanelInspector.IsBridgeV063BrokenNoMilitaryUnitsUpgradeDiag(a))
                parts.Add($"Upgrade[A{a.ArmyGuid}]={ShortenAvailabilityText(a.UpgradeFailureFlags, 56)}");
        }
        int limit = Math.Max(1, maxEntries);
        string joined = string.Join(", ", parts.Take(limit));
        return parts.Count > limit
            ? $"{joined} (+{parts.Count - limit} more; use view_panel(tab=\"military\"))"
            : joined;
    }

    private static bool IsNoneFlags(string? flags) =>
        string.IsNullOrWhiteSpace(flags) || flags.Equals("None", StringComparison.OrdinalIgnoreCase);

    private static string ShortenAvailabilityText(string? text, int max)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;
        string t = text.Trim();
        return t.Length <= max ? t : t[..(max - 1)] + "…";
    }
}
