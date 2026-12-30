using System.Globalization;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

internal static class LiveLateTelemetryPanel
{
    internal static bool IsExtraPreviewSelector(string? tab, string? selector) =>
        TryParseExtraPreview(tab, selector, out _);

    private static bool TryParsePositiveEntitySubSelector(string s, string prefix, out ulong entityGuid)
    {
        entityGuid = 0UL;
        if (!s.StartsWith(prefix, StringComparison.Ordinal)) return false;
        string tail = s[prefix.Length..].Trim();
        return ulong.TryParse(tail, NumberStyles.None, CultureInfo.InvariantCulture, out entityGuid) && entityGuid > 0UL;
    }

    private static int? TryParseDiplomacyExhaustionPeer(string s)
    {
        if (!s.EndsWith(":exhaustion", StringComparison.Ordinal)) return null;
        string left = s[..^":exhaustion".Length].Trim();
        if (left.StartsWith("e", StringComparison.Ordinal)) left = left[1..];
        return int.TryParse(left, NumberStyles.None, CultureInfo.InvariantCulture, out int peer) && peer >= 0
            ? peer
            : (int?)null;
    }

    private static bool TryParseEconomyTransitFilter(string s, out string? kindFilter, out int? terrFilter)
    {
        kindFilter = null;
        terrFilter = null;
        if (s == "transit") return true;
        if (s == "transit:rail") { kindFilter = "Rail"; return true; }
        if (s == "transit:sea") { kindFilter = "Sea"; return true; }
        if (s == "transit:air") { kindFilter = "Air"; return true; }
        if (s == "transit:land") { kindFilter = "Land"; return true; }
        if (s.StartsWith("transit:terr:", StringComparison.Ordinal))
        {
            string raw = s["transit:terr:".Length..].Trim();
            if (int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out int tid) && tid >= 0)
            {
                terrFilter = tid;
                return true;
            }
        }
        return false;
    }

    internal static bool IsLateTelemetrySelector(string? tab, string? selector)
    {
        if (string.IsNullOrWhiteSpace(tab) || string.IsNullOrWhiteSpace(selector))
            return false;
        string t = tab.Trim().ToLowerInvariant();
        string s = selector.Trim().ToLowerInvariant();
        if (t == "military" &&
            (s is "late_war" or "patrols" or "stealth_intel" or
                  "late_war:statuses" or "late_war:attrition" or "late_war:stealth" or "late_war:fortifications" ||
             TryParsePositiveEntitySubSelector(s, "late_war:city:", out _) ||
             TryParsePositiveEntitySubSelector(s, "late_war:army:", out _)))
            return true;
        if (t is "economy" or "empire" or "resources" &&
            (s is "late_society" or "climate" or "culture_trade" or "religion_faith" or "projects" ||
             TryParseEconomyTransitFilter(s, out _, out _)))
            return true;
        if (t == "diplomacy" && (s is "late_diplo" or "exhaustion" || TryParseDiplomacyExhaustionPeer(s).HasValue))
            return true;
        return false;
    }

    internal static bool TryParseExtraPreview(string? tab, string? selector, out NativeExtraQueryRequest? req)
    {
        req = null;
        if (string.IsNullOrWhiteSpace(tab) || string.IsNullOrWhiteSpace(selector))
            return false;
        string t = tab.Trim().ToLowerInvariant();
        string s = selector.Trim();

        if (t is "cities" or "settlements" or "research" or "wonders" or "projects" &&
            s.StartsWith("unlock_fail:", StringComparison.OrdinalIgnoreCase))
        {
            string rest = s["unlock_fail:".Length..].Trim();
            if (rest.Length == 0) return false;
            string defName = rest;
            ulong? cityGuid = null;
            int colon = rest.IndexOf(':');
            if (colon >= 0)
            {
                defName = rest[..colon].Trim();
                string idRaw = rest[(colon + 1)..].Trim();
                if (!ulong.TryParse(idRaw, NumberStyles.None, CultureInfo.InvariantCulture, out ulong parsed) || parsed == 0UL)
                    return false;
                cityGuid = parsed;
            }
            if (defName.Length == 0) return false;
            req = new NativeExtraQueryRequest
            {
                Kind = NativeExtrasChecks.ConstructibleUnlockKind,
                ConstructibleName = defName,
                SettlementGuid = cityGuid
            };
            return true;
        }

        if (t is "diplomacy" &&
            s.StartsWith("ability_fx:", StringComparison.OrdinalIgnoreCase))
        {
            string rest = s["ability_fx:".Length..].Trim();
            if (rest.Length == 0) return false;
            var parts = rest.Split(':');
            if (parts.Length == 1)
            {
                req = new NativeExtraQueryRequest
                {
                    Kind = NativeExtrasChecks.DiplomaticAbilityKind,
                    DiplomaticAbilityName = parts[0].Trim()
                };
                return true;
            }
            if (parts.Length == 2)
            {
                string cat = parts[0].Trim();
                string second = parts[1].Trim();
                if (int.TryParse(second, NumberStyles.None, CultureInfo.InvariantCulture, out int lv))
                {
                    req = new NativeExtraQueryRequest
                    {
                        Kind = NativeExtrasChecks.DiplomaticAbilityKind,
                        AgreementCategory = cat,
                        AgreementLevel = lv
                    };
                    return true;
                }
                req = new NativeExtraQueryRequest
                {
                    Kind = NativeExtrasChecks.DiplomaticAbilityKind,
                    AgreementCategory = cat,
                    DiplomaticAbilityName = second
                };
                return true;
            }
        }

        return false;
    }

    internal static async Task<ToolProcessOutcome> ReadExtraPreviewAsync(
        EmpireCompleteHumanView view,
        int seat,
        int turn,
        string tab,
        string selector,
        string? page,
        Func<NativeExtraQueryRequest, EmpireCompleteHumanView, CancellationToken, Task<NativeExtraQueryResponse?>>? query,
        CancellationToken ct)
    {
        string key = tab.Trim().ToLowerInvariant();
        ToolProcessOutcome Reject(string code, string msg) =>
            new(false, $"ERROR [{code}]: {msg}", new(), view!, code, key);

        if (view?.Meta == null || seat < 0 || view.Meta.EmpireIndex != seat || view.Meta.Turn != turn)
            return Reject("ExtraPreviewUnavailable", $"Refresh your current {key} panel.");
        if (!TryParseExtraPreview(tab, selector, out var req) || req == null)
            return Reject("InvalidExtraPreviewSelector", "Use `unlock_fail:<defName>[:<cityId>]` or `ability_fx:<category>:<level|abilityName>`.");

        req.Viewer = seat;
        req.Turn = turn;
        req.GameId = view.Meta.GameId ?? string.Empty;
        req.LoadId = view.Meta.LoadId ?? string.Empty;

        if (!NativeExtrasChecks.CanQuery(view, req))
        {
            if (req.Kind == NativeExtrasChecks.DiplomaticAbilityKind)
            {
                return Reject("ExtraPreviewOutOfScope",AgreementPreviewGuide.Rejected(view,req,selector));
            }
            return Reject("ExtraPreviewOutOfScope", "Requested definition, agreement ability, or settlement is out of scope.");
        }
        if (query == null)
            return Reject("ExtraPreviewUnavailable", "Live bridge connection is required to inspect this preview.");

        var resp = await query(req, view, ct);
        if (resp == null || !NativeExtrasChecks.SafeResponse(view, view, req, resp))
            return Reject("ExtraPreviewUnavailable", "Could not confirm live preview from the current game state.");

        string formatted = LateSocietyEconomyPanels.FormatExtraQuery(view, resp);
        if (resp.Succeeded != true)
            return Reject("ExtraPreviewUnavailable", formatted);
        if (!PanelPages.ReadSelection(formatted, page, out var paged, city: false))
            return new(false, paged, new(), view, "InvalidPage", key);
        return new(true, paged, new(), view, TargetKey: key);
    }

    internal static ToolProcessOutcome ReadLateTelemetry(
        EmpireCompleteHumanView view,
        string tab,
        string selector,
        string? page) =>
        ReadLateTelemetry(view, tab, selector, page, highCapacity: false);

    internal static ToolProcessOutcome ReadLateTelemetry(
        EmpireCompleteHumanView view,
        string tab,
        string selector,
        string? page,
        bool highCapacity)
    {
        string t = tab.Trim().ToLowerInvariant();
        string s = selector.Trim().ToLowerInvariant();
        string text;

        if (t == "military")
        {
            var data = view.LateWarTelemetry;
            if (data == null || (data.ViewerEmpireIndex.HasValue && data.ViewerEmpireIndex.Value != view.Meta.EmpireIndex))
            {
                text = "Late-game war/stealth telemetry unavailable on this view.";
            }
            else
            {
                var sb = new StringBuilder(1024);
                PromptBudgetPolicy? policy = highCapacity ? PromptBudgetPolicy.HighCapacity1M70 : null;
                if (s == "patrols")
                {
                    sb.AppendLine($"## Air Infrastructure & Patrols | T{view.Meta.Turn} | E{view.Meta.EmpireIndex}");
                    int before = sb.Length;
                    LateWarTelemetryPanels.AppendAirPatrolsAndInfrastructure(sb, data, view, policy);
                    if (sb.Length == before) sb.AppendLine("- No air infrastructure or air patrols observed.");
                }
                else if (s == "stealth_intel")
                {
                    sb.AppendLine($"## Stealth Intel, Agent Cap & Surveillance | T{view.Meta.Turn} | E{view.Meta.EmpireIndex}");
                    int before = sb.Length;
                    LateWarTelemetryPanels.AppendStealthIntelAndSurveillance(sb, data, view);
                    LateWarTelemetryPanels.AppendActiveStealthDetails(sb, view, data);
                    if (sb.Length == before) sb.AppendLine("- No stealth intel, agent cap, surveillance alerts, or active army stealth details observed.");
                }
                else if (s == "late_war:statuses")
                {
                    sb.AppendLine($"## Late-Game Active Statuses (Full List) | T{view.Meta.Turn} | E{view.Meta.EmpireIndex}");
                    LateWarTelemetryPanels.AppendFullLateWarSubView(sb, view, data, "statuses");
                }
                else if (s == "late_war:attrition")
                {
                    sb.AppendLine($"## Late-Game Unit Attrition & Heal Resources (Full List) | T{view.Meta.Turn} | E{view.Meta.EmpireIndex}");
                    LateWarTelemetryPanels.AppendFullLateWarSubView(sb, view, data, "attrition");
                }
                else if (s == "late_war:stealth")
                {
                    sb.AppendLine($"## Late-Game Army Stealth Details (Full List) | T{view.Meta.Turn} | E{view.Meta.EmpireIndex}");
                    LateWarTelemetryPanels.AppendFullLateWarSubView(sb, view, data, "stealth");
                }
                else if (s == "late_war:fortifications")
                {
                    sb.AppendLine($"## Late-Game Settlement Surveillance & District Fortifications (Full List) | T{view.Meta.Turn} | E{view.Meta.EmpireIndex}");
                    LateWarTelemetryPanels.AppendFullLateWarSubView(sb, view, data, "fortifications");
                }
                else if (TryParsePositiveEntitySubSelector(s, "late_war:city:", out ulong cityId))
                {
                    sb.AppendLine($"## Late-Game City Telemetry (settlementId={cityId}) | T{view.Meta.Turn} | E{view.Meta.EmpireIndex}");
                    LateWarTelemetryPanels.AppendFullLateWarSubView(sb, view, data, "city", cityId);
                }
                else if (TryParsePositiveEntitySubSelector(s, "late_war:army:", out ulong armyId))
                {
                    sb.AppendLine($"## Late-Game Army Telemetry (armyId={armyId}) | T{view.Meta.Turn} | E{view.Meta.EmpireIndex}");
                    LateWarTelemetryPanels.AppendFullLateWarSubView(sb, view, data, "army", armyId);
                }
                else
                {
                    sb.AppendLine($"## Late-Game Military, Patrols, Statuses & Stealth Telemetry | T{view.Meta.Turn} | E{view.Meta.EmpireIndex}");
                    LateWarTelemetryPanels.AppendAirPatrolsAndInfrastructure(sb, data, view, policy);
                    LateWarTelemetryPanels.AppendStealthIntelAndSurveillance(sb, data, view);
                    LateWarTelemetryPanels.AppendCompactLateWarDetails(sb, view, data, policy);
                }
                text = sb.ToString().TrimEnd();
            }
        }
        else if (t == "diplomacy")
        {
            var data = view.LateWarTelemetry;
            if (data == null || (data.ViewerEmpireIndex.HasValue && data.ViewerEmpireIndex.Value != view.Meta.EmpireIndex))
            {
                text = "Late-game diplomatic exhaustion & log telemetry unavailable on this view.";
            }
            else
            {
                var sb = new StringBuilder(1024);
                sb.AppendLine($"## Late-Game Diplomatic Exhaustion & History | T{view.Meta.Turn} | E{view.Meta.EmpireIndex}");
                int before = sb.Length;
                if (TryParseDiplomacyExhaustionPeer(s) is int peer)
                {
                    LateWarTelemetryPanels.AppendDiplomaticExhaustionAndLogs(sb, data, peer);
                    if (sb.Length == before) sb.AppendLine($"- No diplomatic exhaustion or log telemetry recorded for E{peer}.");
                }
                else
                {
                    foreach (var row in data.DiplomaticExhaustionAndLogs ?? new())
                        if (row != null && row.OtherEmpireIndex.HasValue)
                            LateWarTelemetryPanels.AppendDiplomaticExhaustionAndLogs(sb, data, row.OtherEmpireIndex.Value);
                    if (sb.Length == before) sb.AppendLine("- No diplomatic exhaustion or log telemetry observed.");
                }
                text = sb.ToString().TrimEnd();
            }
        }
        else
        {
            var soc = view.LateSocietyEconomy;
            if (soc != null && soc.ViewerEmpireIndex.HasValue && soc.ViewerEmpireIndex.Value != view.Meta.EmpireIndex)
                soc = null;
            if (TryParseEconomyTransitFilter(s, out string? kindFilter, out int? terrFilter))
            {
                text = LateSocietyEconomyPanels.FormatTransitNetwork(view, soc?.ExploredTransitLinks, kindFilter, terrFilter, highCapacity);
            }
            else
            {
                text = s switch
                {
                    "climate" => LateSocietyEconomyPanels.FormatClimateAndTimeline(view, soc?.ClimateAndTimeline),
                    "culture_trade" => LateSocietyEconomyPanels.FormatCulturalProximityAndOsmosis(
                        view, soc?.CulturalProximity, soc?.OwnSettlementCultureAndTrade, soc?.OsmosisCooldowns, soc?.RevolutionDetails),
                    "religion_faith" => LateSocietyEconomyPanels.FormatReligionBarriersAndTerritories(
                        view, soc?.ReligionBarriersAndTerritories, compactBaseline: false),
                    "projects" => LateSocietyEconomyPanels.FormatNationalProjectBonuses(view, soc?.NationalProjectLiveBonuses),
                    _ => LateSocietyEconomyPanels.FormatLateTelemetry(view, soc, highCapacity)
                };
            }
        }

        if (!PanelPages.ReadSelection(text, page, out var paged, city: false))
            return new(false, paged, new(), view, "InvalidPage", t);
        return new(true, paged, new(), view, TargetKey: t);
    }
}
