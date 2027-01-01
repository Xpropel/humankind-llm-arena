using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static readonly HashSet<string> HighlightedUnitActionNames = new(StringComparer.Ordinal)
    {
        "Bombard", "UpgradeUnits", "HealUnits", "TransferUnits", "FoundCityWithSettler",
        "CreateCamp", "FoundCity", "Ransack", "CutForest", "StealTerritory", "GiveCamp",
        "WatchCity", "TrackArmy", "ExploitDistrict", "ManipulateCity", "ArmyDecoy",
        "DisruptDistrict", "DisorganizeArmy", "ArmyStealTrade", "UseAirport",
        "AttackArmy", "AttackSettlement", "Siege"
    };

    private static string FormatExactDec(decimal? val) =>
        val.HasValue ? val.Value.ToString("0.###", CultureInfo.InvariantCulture) : "unknown";

    private static string FormatSignedExactDec(decimal? val) =>
        val.HasValue ? val.Value.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture) : "unknown";

    private static string FormatRewardRangeCompact(string label, RewardsRangePreviewDto? range)
    {
        if (range == null || (!range.MinExact.HasValue && !range.MaxExact.HasValue)) return string.Empty;
        if (range.MinExact == 0m && range.MaxExact == 0m) return string.Empty;
        if (range.MinExact == range.MaxExact)
            return $"{label}={FormatExactDec(range.MinExact)}";
        return $"{label}={FormatExactDec(range.MinExact)}-{FormatExactDec(range.MaxExact)}";
    }

    public static bool IsRansackOrInfiltrationSummarySelector(string? targetId)
    {
        string trimmed = targetId?.Trim() ?? string.Empty;
        return trimmed.Equals("ransack", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("ransacks", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("infiltration", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("infiltrations", StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryParseArmyActionsSelector(
        string? targetId,
        EmpireCompleteHumanView? view,
        out ulong armyGuid,
        out int? targetTileIndex)
    {
        armyGuid = 0UL;
        targetTileIndex = null;
        if (string.IsNullOrWhiteSpace(targetId)) return false;
        string[] parts = targetId.Trim().Split(':', StringSplitOptions.TrimEntries);
        if (parts.Length is < 2 or > 3) return false;
        if (!parts[0].Equals("army_actions", StringComparison.OrdinalIgnoreCase)) return false;
        if (!ulong.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out ulong parsedGuid) || parsedGuid == 0UL)
            return false;

        if (parts.Length == 3)
        {
            string rawTile = parts[2];
            if (int.TryParse(rawTile, NumberStyles.None, CultureInfo.InvariantCulture, out int flat) && flat >= 0)
            {
                targetTileIndex = flat;
            }
            else
            {
                int comma = rawTile.IndexOf(',');
                if (comma <= 0 || comma != rawTile.LastIndexOf(',')) return false;
                if (!int.TryParse(rawTile[..comma].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int col) ||
                    !int.TryParse(rawTile[(comma + 1)..].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int row))
                    return false;
                if (view?.Meta == null || view.Meta.WorldWidth <= 0 || view.Meta.WorldHeight <= 0 ||
                    col >= view.Meta.WorldWidth || row >= view.Meta.WorldHeight)
                    return false;
                targetTileIndex = row * view.Meta.WorldWidth + col;
            }
        }

        armyGuid = parsedGuid;
        return true;
    }

    public static bool IsRecognizedStaticMilitarySelector(string? targetId)
    {
        if (string.IsNullOrWhiteSpace(targetId)) return true;
        string s = targetId.Trim();
        if (ulong.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out _)) return true;
        if (s.Equals("operations", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("air", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("reports", StringComparison.OrdinalIgnoreCase) ||
            IsMilitaryNativePreviewsSelector(s) ||
            IsRansackOrInfiltrationSummarySelector(s))
            return true;
        return s.StartsWith("squadron:", StringComparison.OrdinalIgnoreCase) ||
               s.StartsWith("battle:", StringComparison.OrdinalIgnoreCase) ||
               s.StartsWith("unit:", StringComparison.OrdinalIgnoreCase);
    }

    public static string FormatUnknownMilitarySelectorError(string selection) =>
        $"ERROR [UnknownMilitarySelector]: Unrecognized military targetId='{selection}'. Valid selectors: omit targetId (overview), `previews` (full native preview catalog), `<armyId>` (digits only for your army roster), `unit:<unitId>`, `operations`, `army_actions:<armyId>` (optional `:<x>,<y>` or `:<tileIndex>`), `actions:army:<armyId>`, `actions:squadron:<squadronId>`, `cut_forest:<armyId>`, `ransack` (`ransacks`/`infiltrations`), `ransack:<armyId>:<terr>`, `ransack_trade:<tile|x,y>`, `infiltrate:<armyId>:<terr>`, `infiltrate_fx:active:<armyId|infoIdx>`, `infiltrate_fx:<armyId>[:<unitId>]:<type>:<tile|x,y>`, `steal_target:<armyId>:<terr>`, `leech:<armyId>:<terr>`, `stealing_trade:army:<armyId>` (`stealing_trade:<infoIdx>`), `manipulated:<cityId>`, `stealth:<armyId>` (`stealth:squadron:<squadronId>`), `stealth_detection:<terr>`, `late_war` (`late_war:statuses`, `late_war:attrition`, `late_war:stealth`, `late_war:fortifications`, `late_war:city:<id>`, `late_war:army:<id>`), `patrols`, `patrol:<squadronId>`, `airport:<armyId>:<dep>:<arr>`, `stealth_intel`, `air`, `squadron:<squadronId>`, `reports`, `anti_air:<terrIdx>[:<empireIdx>]`, `<cityId>:fortification:<districtGuid>` (own built districts only), `battle:<id>` (`:roster`, `:retreat`, `:join:<armyId>:<tile|x,y>`), `bombard:<op>:<formationId>:<units>:<x>:<y>`, `nuclear:<squadronId>[:<x>,<y>]`, `unit_props:<strategicUnitId>`, `unit_def:<defName>[:<cityId>]`, `veterancy:<strategicUnitId>`, `status_fx:<guid>`, `range:<armyId>:<maxTurns>`.";

    private static string FormatActionFailureFlagsReadable(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "unknown";
        var tokens = new List<string>(4);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string part in raw.Split(new[] { '|', ',' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string tok = part.Trim();
            if (tok.Length == 0) continue;
            if (seen.Add(tok)) tokens.Add(tok);
        }
        if (tokens.Count == 0) return "unknown";
        if (tokens.Count > 1) tokens.RemoveAll(t => string.Equals(t, "None", StringComparison.OrdinalIgnoreCase));
        return tokens.Count == 0 ? "None" : string.Join(", ", tokens);
    }

    private sealed class UnitActionProfile
    {
        public string Label { get; init; } = string.Empty;
        public List<ulong> UnitGuids { get; } = new();
        public List<string> Ready { get; init; } = new();
        public List<string> BlockedHighlighted { get; init; } = new();
        public List<(string Flags, List<string> Actions)> BlockedOther { get; init; } = new();
        public List<string> Unknown { get; init; } = new();
        public bool HadOnlySentinelCount { get; init; }
        public bool HasNoActions { get; init; }
        public bool ActionsUnavailable { get; init; }
    }

    public static string FormatArmyActionsPanel(EmpireCompleteHumanView view, ArmyUnitsActionResponseDto? resp)
    {
        string seat = view?.Meta != null && view.Meta.EmpireIndex >= 0 ? $"E{view.Meta.EmpireIndex}" : "E?";
        string turn = view?.Meta != null && view.Meta.Turn >= 0 ? $"T{view.Meta.Turn}" : "T?";
        string frame = resp?.SandboxFrame.HasValue == true
            ? $"F{resp.SandboxFrame.Value.ToString(CultureInfo.InvariantCulture)}"
            : "F?";

        var sb = new StringBuilder(1024);
        if (resp == null || !resp.Succeeded)
        {
            sb.AppendLine($"## Mixed-Army Per-Unit Actions Unavailable | {seat} {turn} {frame}");
            sb.AppendLine($"- ArmyGuid: `{(resp?.Selection?.ArmyGuid is ulong ag ? ag.ToString(CultureInfo.InvariantCulture) : "unknown")}`");
            sb.AppendLine($"- RequestStatus: `{(string.IsNullOrWhiteSpace(resp?.RequestStatus) ? "unknown" : resp.RequestStatus)}`");
            sb.AppendLine("Read only. Native RequestArmyUnitsAction evaluation for the current frame; no order sent.");
            return SanitizePlayerText(sb.ToString().TrimEnd());
        }

        var army = view?.Military?.OwnArmies?.FirstOrDefault(a => a != null && a.ArmyGuid == resp.ArmyGuid);
        string loc = army != null ? $" @ ({army.Column},{army.Row}) Terr#{army.TerritoryIndex}" : string.Empty;
        sb.AppendLine($"## Mixed-Army Per-Unit Actions | {seat} {turn} {frame}");
        sb.AppendLine($"- Own Army `armyId={resp.ArmyGuid}`{loc} | Units=`{(resp.Units != null ? resp.Units.Count.ToString(CultureInfo.InvariantCulture) : "unknown")}`");
        if (resp.TargetTileIndex.HasValue)
        {
            string targetCoords = resp.TargetColumn.HasValue && resp.TargetRow.HasValue
                ? $"({resp.TargetColumn.Value},{resp.TargetRow.Value}) [tile={resp.TargetTileIndex.Value}]"
                : $"tile={resp.TargetTileIndex.Value}";
            sb.AppendLine($"- TargetTile: {targetCoords}");
        }
        bool readySettler = false;
        if (resp.Units == null || resp.Units.Count == 0)
        {
            sb.AppendLine("- No unit action rows returned.");
        }
        else
        {
            var groupedProfiles = new Dictionary<string, UnitActionProfile>(StringComparer.Ordinal);
            var profileOrder = new List<string>(resp.Units.Count);
            for (int i = 0; i < resp.Units.Count; i++)
            {
                var u = resp.Units[i];
                if (u == null) continue;
                string label = OfficialEnglishLocalization.FormatDefinitionLabel(u.LocalizedName, u.DefinitionName);

                var ready = new List<string>();
                var blockedHighlighted = new List<string>();
                var blockedOtherByFlags = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                var blockedOtherOrder = new List<string>();
                var unknown = new List<string>();
                int sentinelCount = 0;
                int? rawCount = u.Actions != null ? (int?)u.Actions.Count : null;

                if (u.Actions != null)
                {
                    foreach (var act in u.Actions)
                    {
                        if (act == null || string.IsNullOrWhiteSpace(act.ActionName)) continue;
                        string actName = act.ActionName.Trim();
                        if (string.Equals(actName, "Count", StringComparison.OrdinalIgnoreCase) || act.ActionValue == 33)
                        {
                            sentinelCount++;
                            continue;
                        }
                        if (act.IsValid == true)
                        {
                            ready.Add(actName);
                            if (actName == "FoundCityWithSettler" && act.FailureFlags == "None") readySettler = true;
                        }
                        else if (act.IsValid == false)
                        {
                            string flags = FormatActionFailureFlagsReadable(act.FailureFlags);
                            if (HighlightedUnitActionNames.Contains(actName))
                            {
                                blockedHighlighted.Add($"{actName}({flags})");
                            }
                            else
                            {
                                if (!blockedOtherByFlags.TryGetValue(flags, out var bucket))
                                {
                                    bucket = new List<string>();
                                    blockedOtherByFlags[flags] = bucket;
                                    blockedOtherOrder.Add(flags);
                                }
                                bucket.Add(actName);
                            }
                        }
                        else
                        {
                            unknown.Add(actName);
                        }
                    }
                }

                bool actionsUnavailable = !rawCount.HasValue;
                bool hasNoActions = rawCount == 0;
                bool hadOnlySentinel = rawCount is int rc && rc > 0 && sentinelCount == rc;
                var blockedOtherList = new List<(string Flags, List<string> Actions)>(blockedOtherOrder.Count);
                foreach (string fk in blockedOtherOrder)
                    blockedOtherList.Add((fk, blockedOtherByFlags[fk]));

                string sig = string.Concat(
                    u.DefinitionName ?? string.Empty, "|", u.LocalizedName ?? string.Empty, "||",
                    actionsUnavailable ? "UNAVAILABLE" : hasNoActions ? "EMPTY" : hadOnlySentinel ? "SENTINEL" : "DATA", "||R:",
                    string.Join(",", ready), "||H:",
                    string.Join(";", blockedHighlighted), "||O:",
                    string.Join(";", blockedOtherList.Select(kv => $"{kv.Flags}={string.Join(",", kv.Actions)}")), "||U:",
                    string.Join(",", unknown));

                if (!groupedProfiles.TryGetValue(sig, out var profile))
                {
                    profile = new UnitActionProfile
                    {
                        Label = label,
                        Ready = ready,
                        BlockedHighlighted = blockedHighlighted,
                        BlockedOther = blockedOtherList,
                        Unknown = unknown,
                        HadOnlySentinelCount = hadOnlySentinel,
                        HasNoActions = hasNoActions,
                        ActionsUnavailable = actionsUnavailable
                    };
                    groupedProfiles[sig] = profile;
                    profileOrder.Add(sig);
                }
                profile.UnitGuids.Add(u.UnitGuid);
            }
            foreach (string key in profileOrder)
            {
                var p = groupedProfiles[key];
                if (p.UnitGuids.Count == 1)
                {
                    sb.AppendLine($"### unitId=`{p.UnitGuids[0]}` {p.Label}");
                }
                else
                {
                    string idList = string.Join(", ", p.UnitGuids.Select(id => $"`{id}`"));
                    sb.AppendLine($"### {p.UnitGuids.Count}x {p.Label} (identical action profile; unitIds: {idList})");
                }

                if (p.ActionsUnavailable)
                {
                    sb.AppendLine("- Actions: unavailable (not provided in response).");
                    continue;
                }
                if (p.HasNoActions)
                {
                    sb.AppendLine("- Actions: none");
                    continue;
                }
                if (p.HadOnlySentinelCount)
                {
                    sb.AppendLine("- Actions: unavailable (legacy invalid sentinel `Count` entries omitted).");
                    continue;
                }

                sb.AppendLine($"- Ready ({p.Ready.Count}): [{(p.Ready.Count > 0 ? string.Join(", ", p.Ready) : "None")}]");
                if (p.Ready.Contains("Siege", StringComparer.Ordinal))
                    sb.AppendLine("- Note: per-unit `Siege` Ready reflects `RequestArmyUnitsAction` only; there is no standalone start-siege bridge order (`actions:army:<armyId>` may report `NotImplemented`). Verify city/district engagement with `battle_preview` before `attack`.");
                if (p.BlockedHighlighted.Count > 0)
                    sb.AppendLine($"- Blocked Key Actions: {string.Join("; ", p.BlockedHighlighted)}");
                foreach (var (flags, actions) in p.BlockedOther)
                    sb.AppendLine($"- Other Blocked ({flags}): [{string.Join(", ", actions)}]");
                if (p.Unknown.Count > 0)
                    sb.AppendLine($"- Unknown ({p.Unknown.Count}): [{string.Join(", ", p.Unknown)}]");
            }
        }
        sb.AppendLine(readySettler && view?.Meta?.BridgeVersion == "0.6.20"
            ? "Read only. Native RequestArmyUnitsAction checks each unit. FoundCityWithSettler Ready does not confirm a route. `actions:army:<armyId>` checks the current site. No order sent."
            : "Read only. Native RequestArmyUnitsAction per-unit check for the current frame (for army-wide target/cost legality see `actions:army:<armyId>`); no order sent.");
        return SanitizePlayerText(sb.ToString().TrimEnd());
    }

    internal static string FormatRansackInlineDetails(ActiveRansackDto rk)
    {
        if (rk == null) return string.Empty;
        var parts = new List<string>(6);
        var rewards = new List<string>(6);
        void AddR(string label, RewardsRangePreviewDto? range)
        {
            string s = FormatRewardRangeCompact(label, range);
            if (s.Length > 0) rewards.Add(s);
        }
        AddR("Food", rk.FoodRewardEstimated);
        AddR("Sci", rk.ScienceRewardEstimated);
        AddR("Money", rk.MoneyRewardEstimated);
        AddR("Fame", rk.FameRewardEstimated);
        AddR("Inf", rk.InfluenceRewardEstimated);
        if (rk.PopulationRewardEstimated is { } pop && (pop.MinExact > 0m || pop.MaxExact > 0m))
        {
            string popStr = pop.MinExact == pop.MaxExact
                ? $"Pop={FormatExactDec(pop.MinExact)}"
                : $"Pop={FormatExactDec(pop.MinExact)}-{FormatExactDec(pop.MaxExact)}";
            rewards.Add(popStr);
        }
        if (rewards.Count > 0) parts.Add($"EstRewards=[{string.Join(", ", rewards)}]");
        if ((rk.DiplomaticMoralGainForInitiatorExact is decimal initWs && initWs != 0m) ||
            (rk.DiplomaticMoralGainForTargetExact is decimal tgtWs && tgtWs != 0m))
            parts.Add($"WarSupport(Init={FormatSignedExactDec(rk.DiplomaticMoralGainForInitiatorExact)},Tgt={FormatSignedExactDec(rk.DiplomaticMoralGainForTargetExact)})");
        if (rk.AffectedTradeRouteCount is int trCount && trCount > 0)
            parts.Add($"SeveredTradeRoutes={trCount}");
        return parts.Count == 0 ? string.Empty : " | " + string.Join(" | ", parts);
    }

    internal static string InfiltrationTarget(ActiveInfiltrationDto inf) =>
        inf.TargetEmpireIndex is >=0 ? $"E{inf.TargetEmpireIndex}" : "unknown empire";

    internal static string FormatInfiltrationGainsInline(ActiveInfiltrationDto inf)
    {
        var g = inf?.Gains;
        if (g == null) return string.Empty;
        var parts = new List<string>(6);
        void AddF(string label, decimal? val)
        {
            if (val.HasValue && val.Value != 0m) parts.Add($"{label}={FormatSignedExactDec(val)}");
        }
        AddF("Food", g.FoodExact);
        AddF("Ind", g.IndustryExact);
        AddF("Money", g.MoneyExact);
        AddF("Sci", g.ScienceExact);
        AddF("Stab", g.PublicOrderExact);
        AddF("Faith", g.FaithExact);
        AddF("Inf", g.InfluenceExact);
        AddF("Detect", g.StealthDetectionExact);
        if (!string.IsNullOrWhiteSpace(g.ResourceAccess) && g.ResourceAccessCount is int rc && rc > 0)
            parts.Add($"Resource={g.ResourceAccess}x{rc}");
        if (g.LeverageGain is int lg && lg != 0)
        {
            string targetEmp = g.LeverageAgainstEmpireIndex.HasValue ? $" vs E{g.LeverageAgainstEmpireIndex.Value}" : "";
            parts.Add($"Leverage={lg:+0;-0;0}{targetEmp}");
        }
        return parts.Count == 0 ? string.Empty : $" | Gains=[{string.Join(", ", parts)}]";
    }

    // The projected -1 covers unresolved and undisclosed targets as well as neutral sites.
    internal static string CompactRansack(EmpireCompleteHumanView v,ActiveRansackDto row)
    {
        string Side(int owner)=>ViewerMapProjection.KnowsOwner(v,owner)?$"E{owner}":"owner unknown";
        string district=string.IsNullOrWhiteSpace(row.DistrictDefinitionName)?"":$" `{row.DistrictDefinitionName}`";
        return $"Army `{row.ArmyGuid}` ({Side(row.ArmyEmpireIndex)}) vs {Side(row.TargetEmpireIndex)}{district} "+
            $"@({row.Column},{row.Row}) [{row.RemainingTurns}t left]";
    }

    public static string FormatRansacksAndInfiltrationsPanel(EmpireCompleteHumanView view)
    {
        int? seat = view?.Meta != null && view.Meta.EmpireIndex >= 0 ? (int?)view.Meta.EmpireIndex : null;
        int? turn = view?.Meta != null && view.Meta.Turn >= 0 ? (int?)view.Meta.Turn : null;
        string seatLabel = seat is int s ? $"E{s}" : "Eunknown";
        string turnLabel = turn is int t ? $"T{t}" : "Tunknown";
        var mil = view?.Military;
        var sb = new StringBuilder(1024);
        sb.AppendLine($"## Active Ransacks, Infiltrations & Trade Thefts | {seatLabel} {turnLabel}");

        var activeRansacks = mil?.ActiveRansacks?.Where(ActionAvailabilityEvaluator.IsAllocatedRansack).ToList() ?? new();
        sb.AppendLine($"### Active Ransacks ({activeRansacks.Count})");
        if (activeRansacks.Count == 0)
        {
            sb.AppendLine("- None currently active.");
        }
        else
        {
            foreach (var rk in activeRansacks)
            {
                string armyActor = view != null
                    ? V065FollowupRenderFacts.FormatBattleReportActorLabel(view, rk.ArmyEmpireIndex)
                    : $"E{rk.ArmyEmpireIndex}";
                string targetOwner = rk.TargetEmpireIndex >= 0
                    ? (view != null ? V065FollowupRenderFacts.FormatBattleReportActorLabel(view, rk.TargetEmpireIndex) : $"E{rk.TargetEmpireIndex}")
                    : ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) ? "owner unknown" : "Unclaimed/Neutral";
                string dist = !string.IsNullOrWhiteSpace(rk.DistrictDefinitionName)
                    ? OfficialEnglishLocalization.FormatDefinitionLabel(null, rk.DistrictDefinitionName)
                    : string.Empty;
                string targetType = !string.IsNullOrWhiteSpace(rk.TargetType) ? rk.TargetType.Trim() : string.Empty;
                string targetDesc = dist.Length > 0 && targetType.Length > 0
                    ? $"{targetOwner} {dist} ({targetType})"
                    : dist.Length > 0 ? $"{targetOwner} {dist}"
                    : targetType.Length > 0 ? $"{targetOwner} {targetType}"
                    : targetOwner;
                bool showAdminCenter = rk.IsAdministrativeCenter == true &&
                    rk.TargetEmpireIndex >= 0 &&
                    !string.Equals(targetType, "RoundHouse", StringComparison.OrdinalIgnoreCase);
                string adminTag = showAdminCenter ? " [AdminCenter]" : string.Empty;
                string hpTag = rk.HealthRatioExact.HasValue
                    ? $", HP={FormatExactDec(rk.HealthRatioExact * 100m)}%" +
                      (rk.ExtraHealthRatioExact is decimal eh && eh >= 0m ? $" (+{FormatExactDec(eh * 100m)}%)" : "")
                    : string.Empty;
                sb.AppendLine($"- Army `{rk.ArmyGuid}` ({armyActor}) -> {targetDesc}{adminTag} @ ({rk.Column},{rk.Row}) | TurnsLeft=`{FormatTurnTimer(rk.RemainingTurns, rk.InitialDuration)}`{hpTag}");
                string details = FormatRansackInlineDetails(rk);
                if (details.Length > 0)
                    sb.AppendLine("  " + details.TrimStart(' ', '|'));
                if (rk.PopulationRewardEstimated?.DestinationSettlementGuid is ulong destGuid)
                    sb.AppendLine($"  PopRewardDestinationSettlement=`{destGuid}`");
                if (rk.AffectedTradeRoutes is { Count: > 0 })
                {
                    string pairs = string.Join(", ", rk.AffectedTradeRoutes.Select(tr =>
                        $"{(tr.ResourceOwnerEmpireIndex.HasValue ? $"E{tr.ResourceOwnerEmpireIndex.Value}" : "E?")}->{(tr.DestinationEmpireIndex.HasValue ? $"E{tr.DestinationEmpireIndex.Value}" : "E?")}"));
                    sb.AppendLine($"  AffectedTradeRoutePairs: [{pairs}]");
                }
            }
        }

        var activeInfs = seat is int infSeat
            ? (mil?.ActiveInfiltrations?
                .Where(i => i != null && i.ArmyEmpireIndex == infSeat && ActionAvailabilityEvaluator.IsAllocatedInfiltration(i))
                .ToList() ?? new())
            : new();
        sb.AppendLine($"### Active Own Agent Infiltrations ({activeInfs.Count})");
        if (activeInfs.Count == 0)
        {
            sb.AppendLine("- None currently active.");
        }
        else
        {
            foreach (var inf in activeInfs)
            {
                string unitTag = inf.OwnUnitGuid.HasValue ? $", unitId=`{inf.OwnUnitGuid.Value}`" : string.Empty;
                string setup = FormatTurnTimer(inf.InfiltrationTurnsRemaining, inf.InfiltrationTurnsTotal);
                string effect = FormatTurnTimer(inf.EffectTurnsRemaining, inf.EffectTurnsTotal);
                string gains = FormatInfiltrationGainsInline(inf);
                sb.AppendLine($"- Army `{inf.ArmyGuid}`{unitTag} executing `{inf.InfiltrationType}` vs {EnginePanelInspector.InfiltrationTarget(inf)} @ ({inf.Column},{inf.Row}) | SetupLeft=`{setup}`t, EffectLeft=`{effect}`t, Finished=`{inf.IsFinished}`{gains}");
            }
        }

        var activeThefts = seat is int theftSeat
            ? (mil?.ActiveTradeThefts?
                .Where(t => t != null && t.StealerEmpireIndex == theftSeat && ActionAvailabilityEvaluator.IsAllocatedTradeTheft(t))
                .ToList() ?? new())
            : new();
        if (activeThefts.Count > 0)
        {
            sb.AppendLine($"### Active Own Trade Route Thefts ({activeThefts.Count})");
            foreach (var st in activeThefts)
            {
                string armyTag = st.ArmyGuid is ulong ag && ag != 0UL ? $"Army `{ag}` " : string.Empty;
                string phasePart = st.IsStealing == true && st.SetupRemainingTurns == 0
                    ? $"IsStealing=`{st.IsStealing}`, Phase=`Stealing (setup complete)`"
                    : $"IsStealing=`{st.IsStealing}`, SetupLeft={FormatTurnTimerSuffix(st.SetupRemainingTurns)}";
                sb.AppendLine($"- {armyTag}Stealer=E{st.StealerEmpireIndex} @ ({st.Column},{st.Row}) [tile {st.TileIndex}] | {phasePart}");
            }
        }

        sb.AppendLine("- *Targeted Previews*: `ransack:<armyId>:<terr>`, `infiltrate:<armyId>:<terr>`, `infiltrate_fx:active:<armyId>`, `stealing_trade:army:<armyId>`.");
        return SanitizePlayerText(sb.ToString().TrimEnd());
    }

    internal static string FormatOwnBattleUnitActionFlags(BattleCompleteState battle, int viewerEmpireIndex, bool paused=false)
    {
        if (battle?.BattleUnits == null || viewerEmpireIndex < 0) return string.Empty;
        var items = new List<string>();
        foreach (var bu in battle.BattleUnits)
        {
            if (bu == null || bu.EmpireIndex != viewerEmpireIndex || !bu.OwnBattleUnitGuid.HasValue ||
                string.IsNullOrWhiteSpace(bu.OwnActionDoneInBattleFlags) ||
                string.Equals(bu.OwnActionDoneInBattleFlags, "HasNotPlayed", StringComparison.Ordinal))
                continue;
            items.Add($"bu={bu.OwnBattleUnitGuid.Value}:{bu.OwnActionDoneInBattleFlags}");
        }
        return items.Count == 0 ? string.Empty : $", OwnBattleActionFlags=[{string.Join(", ", items)}] (cumulative across battle rounds.{(paused ? "" : " Check the current roster and cursor for available actions.")})";
    }

    internal static string FormatTurnTimer(int? remaining, int? total = null)
    {
        if (!remaining.HasValue || remaining.Value < 0) return "unknown";
        if (remaining.Value == int.MaxValue) return "permanent";
        string remText = remaining.Value.ToString(CultureInfo.InvariantCulture);
        if (total.HasValue)
        {
            if (total.Value == int.MaxValue) return $"{remText}/permanent";
            if (total.Value >= 0) return $"{remText}/{total.Value.ToString(CultureInfo.InvariantCulture)}";
        }
        return remText;
    }

    internal static string FormatTurnTimerLeft(int? remaining, int? total = null)
    {
        string core = FormatTurnTimer(remaining, total);
        return core is "unknown" or "permanent" ? core : $"{core}t left";
    }

    internal static string FormatTurnTimerSuffix(int? remaining)
    {
        string core = FormatTurnTimer(remaining);
        return core is "unknown" or "permanent" ? $"`{core}`" : $"`{core}`t";
    }
}
