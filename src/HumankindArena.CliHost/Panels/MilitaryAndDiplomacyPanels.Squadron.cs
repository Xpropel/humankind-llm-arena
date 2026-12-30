using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static string FormatSquadronExact(decimal? value) =>
        value.HasValue ? value.Value.ToString("0.######", CultureInfo.InvariantCulture) : "unknown";

    private static string FormatSquadronSignedExact(decimal? value) =>
        value.HasValue ? value.Value.ToString("+0.######;-0.######;0", CultureInfo.InvariantCulture) : "unknown";

    private static string CleanSquadronToken(string? value)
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

    public static string FormatArmyAttackRangeTag(ArmyCompleteState? army) =>
        army?.AttackRange is float r && float.IsFinite(r) && r > 0f
            ? $", Range=`{ViewerUnitFacts.Number(r)}`"
            : string.Empty;

    /// <summary>
    /// Resolves viewer-owned patrolling unit GUIDs against <c>OwnSquadrons</c> and <c>OwnArmies</c>
    /// (strictly seat-isolated: foreign formations are never inspected) so patrol panels display
    /// human-readable unit names/definitions and squadron/army/airfield associations instead of bare GUIDs.
    /// </summary>
    public static Dictionary<ulong, string> BuildOwnPatrolUnitLabels(EmpireCompleteHumanView? view)
    {
        var map = new Dictionary<ulong, string>();
        if (view?.Meta == null || view.Meta.EmpireIndex < 0 || view.Military == null)
            return map;

        int seat = view.Meta.EmpireIndex;
        if (view.Military.OwnSquadrons != null)
        {
            foreach (var sq in view.Military.OwnSquadrons)
            {
                if (sq == null || sq.OwnerEmpireIndex != seat || sq.SquadronGuid == 0UL || sq.Units == null)
                    continue;
                string sqLoc = sq.Column >= 0 && sq.Row >= 0
                    ? $"squadronId={sq.SquadronGuid} @ ({sq.Column},{sq.Row})"
                    : $"squadronId={sq.SquadronGuid}";
                string siteLabel = IsMissileSquadron(sq) ? "siloId" : "airfieldId";
                string siteTag = sq.OwnAirfieldDistrictGuid is ulong afId && afId != 0UL
                    ? $", {siteLabel}={afId}"
                    : (sq.OwnCarrierArmyGuid is ulong carId && carId != 0UL
                        ? $", carrier armyId={carId}"
                        : string.Empty);
                foreach (var u in sq.Units)
                {
                    if (u?.UnitGuid is not ulong ug || ug == 0UL || map.ContainsKey(ug))
                        continue;
                    string label = OfficialEnglishLocalization.FormatDefinitionLabel(u.LocalizedName, u.DefinitionName);
                    map[ug] = $"unitId={ug} {label} [{sqLoc}{siteTag}]";
                }
            }
        }

        if (view.Military.OwnArmies != null)
        {
            foreach (var army in view.Military.OwnArmies)
            {
                if (army == null || army.OwnerEmpireIndex != seat || army.ArmyGuid == 0UL || army.Units == null)
                    continue;
                string armyLoc = army.Column >= 0 && army.Row >= 0
                    ? $"armyId={army.ArmyGuid} @ ({army.Column},{army.Row})"
                    : $"armyId={army.ArmyGuid}";
                foreach (var u in army.Units)
                {
                    if (u?.UnitGuid is not ulong ug || ug == 0UL || map.ContainsKey(ug))
                        continue;
                    string label = OfficialEnglishLocalization.FormatDefinitionLabel(u.LocalizedName, u.DefinitionName);
                    map[ug] = $"unitId={ug} {label} [{armyLoc}]";
                }
            }
        }

        return map;
    }

    public static string FormatOwnPatrollingUnitsList(EmpireCompleteHumanView? view, List<ulong>? ownPatrollingUnitGuids)
    {
        if (ownPatrollingUnitGuids == null) return "unknown";
        if (ownPatrollingUnitGuids.Count == 0) return "none";
        var labels = BuildOwnPatrolUnitLabels(view);
        if (labels.Count == 0)
            return string.Join(", ", ownPatrollingUnitGuids);
        var parts = new List<string>(ownPatrollingUnitGuids.Count);
        foreach (ulong ug in ownPatrollingUnitGuids)
        {
            parts.Add(labels.TryGetValue(ug, out string? resolved)
                ? resolved
                : ug.ToString(CultureInfo.InvariantCulture));
        }
        return string.Join("; ", parts);
    }

    public static void AppendOwnSquadronTelemetryLines(StringBuilder sb, SquadronCompleteState? sq) =>
        AppendOwnSquadronTelemetryLines(sb, sq, compact: false);

    public static void AppendOwnSquadronTelemetryLines(StringBuilder sb, SquadronCompleteState? sq, bool compact)
    {
        if (sb == null || sq == null) return;
        string detail = FormatOwnSquadronTelemetryDetail(sq, compact);
        if (detail.Length > 0)
            sb.AppendLine($"  - **Squadron Telemetry**: {detail}");
    }

    public static string FormatOwnSquadronTelemetryDetail(SquadronCompleteState? sq) =>
        FormatOwnSquadronTelemetryDetail(sq, compact: false);

    public static string FormatOwnSquadronTelemetryDetail(SquadronCompleteState? sq, bool compact)
    {
        if (sq == null) return string.Empty;
        var parts = new List<string>(4);

        if (!string.IsNullOrWhiteSpace(sq.OwnAwakeState))
        {
            string cleanedAwake = CleanSquadronToken(sq.OwnAwakeState);
            if (!compact || !string.Equals(cleanedAwake, "Awake", StringComparison.OrdinalIgnoreCase))
                parts.Add($"Awake=`{cleanedAwake}`");
        }

        if (sq.OwnAirfieldDistrictGuid.HasValue ||
            !string.IsNullOrWhiteSpace(sq.OwnAirfieldStatus) ||
            !string.IsNullOrWhiteSpace(sq.OwnAirfieldInactiveFlags))
        {
            string guidPart = sq.OwnAirfieldDistrictGuid.HasValue
                ? $"districtId={sq.OwnAirfieldDistrictGuid.Value}"
                : "districtId=unknown";
            string rawStatus = sq.OwnAirfieldStatus?.Trim() ?? string.Empty;
            string rawInactive = sq.OwnAirfieldInactiveFlags?.Trim() ?? string.Empty;
            bool statusImpaired = rawStatus.Length > 0 &&
                                  !string.Equals(rawStatus, "None", StringComparison.OrdinalIgnoreCase) &&
                                  !string.Equals(rawStatus, "Normal", StringComparison.OrdinalIgnoreCase);
            bool inactiveImpaired = rawInactive.Length > 0 &&
                                    !string.Equals(rawInactive, "None", StringComparison.OrdinalIgnoreCase);
            bool statusNormal = string.Equals(rawStatus, "Normal", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(rawStatus, "None", StringComparison.OrdinalIgnoreCase);
            bool inactiveNone = string.Equals(rawInactive, "None", StringComparison.OrdinalIgnoreCase);
            string statusDisp = rawStatus.Length > 0 ? CleanSquadronToken(rawStatus) : "unknown";
            string inactiveDisp = rawInactive.Length > 0 ? CleanSquadronToken(rawInactive) : "unknown";
            bool isMissile = IsMissileSquadron(sq);
            string homeLabel = isMissile ? "Silo" : "Airfield";
            string impairedLabel = isMissile ? "SILO IMPAIRED" : "AIRFIELD IMPAIRED";
            if (statusImpaired || inactiveImpaired)
            {
                parts.Add($"{homeLabel}=`{guidPart}` **[{impairedLabel}: Status=`{statusDisp}`, Inactive=`{inactiveDisp}`]**");
            }
            else if (compact && statusNormal && inactiveNone)
            {
                if (sq.OwnAirfieldDistrictGuid.HasValue)
                    parts.Add($"{homeLabel}=`{guidPart}`");
            }
            else
            {
                parts.Add($"{homeLabel}=`{guidPart}` (Status=`{statusDisp}`, Inactive=`{inactiveDisp}`)");
            }
        }

        if (sq.OwnPatrolQueuedUnitGuids is { Count: > 0 })
            parts.Add($"PatrolEndTurnQueue=[{string.Join(", ", sq.OwnPatrolQueuedUnitGuids)}]");

        string rawRegenFail = sq.OwnStealthRegenFailures?.Trim() ?? string.Empty;
        string rawUncovered = sq.OwnUncoveredCauseFlags?.Trim() ?? string.Empty;
        bool hasStealth =
            (sq.OwnStealthMaxExact.HasValue && sq.OwnStealthMaxExact.Value > 0m) ||
            (sq.OwnStealthValueExact.HasValue && sq.OwnStealthValueExact.Value > 0m) ||
            (sq.OwnStealthRegenExact.HasValue && sq.OwnStealthRegenExact.Value != 0m) ||
            sq.OwnTurnsToReplenishStealth.HasValue ||
            sq.OwnTurnsToDepleteStealth.HasValue ||
            (rawRegenFail.Length > 0 && !string.Equals(rawRegenFail, "None", StringComparison.OrdinalIgnoreCase)) ||
            (rawUncovered.Length > 0 &&
             !string.Equals(rawUncovered, "None", StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(rawUncovered, "NoUnitsCanBeStealth", StringComparison.OrdinalIgnoreCase));

        if (hasStealth)
        {
            var stealthParts = new List<string>(6)
            {
                $"Stealth=`{FormatSquadronExact(sq.OwnStealthValueExact)}/{FormatSquadronExact(sq.OwnStealthMaxExact)}`",
                $"StealthRegen=`{FormatSquadronSignedExact(sq.OwnStealthRegenExact)}`"
            };
            if (sq.OwnTurnsToReplenishStealth.HasValue)
                stealthParts.Add($"TurnsToReplenish=`{sq.OwnTurnsToReplenishStealth.Value}`");
            if (sq.OwnTurnsToDepleteStealth.HasValue)
                stealthParts.Add($"TurnsToDeplete=`{sq.OwnTurnsToDepleteStealth.Value}`");
            if (rawRegenFail.Length > 0)
                stealthParts.Add($"RegenFailures=`{CleanSquadronToken(rawRegenFail)}`");
            if (rawUncovered.Length > 0)
                stealthParts.Add($"Uncovered=`{CleanSquadronToken(rawUncovered)}`");
            parts.Add(string.Join(", ", stealthParts));
        }

        return parts.Count == 0 ? string.Empty : string.Join(" | ", parts);
    }

    private static string AppendAirOperationsSquadronTelemetry(string rendered, EmpireCompleteHumanView view, string? token)
    {
        if (string.IsNullOrEmpty(rendered) ||
            rendered.StartsWith("No matching own squadron", StringComparison.Ordinal) ||
            view?.Meta == null || view.Meta.EmpireIndex < 0 || view.Military == null)
        {
            return rendered;
        }

        int seat = view.Meta.EmpireIndex;
        List<SquadronCompleteState> targets;
        ulong? focusSquadronGuid = null;
        HashSet<ulong>? focusUnitIds = null;
        if (token != null)
        {
            if (!ulong.TryParse(token, out ulong id) || FieldOperationRules.Squadron(view, id) is not { } sq)
                return rendered;
            targets = new List<SquadronCompleteState> { sq };
            focusSquadronGuid = sq.SquadronGuid;
            focusUnitIds = sq.Units?
                .Where(u => u != null && u.UnitGuid is ulong ug && ug != 0UL)
                .Select(u => u.UnitGuid!.Value)
                .ToHashSet() ?? new HashSet<ulong>();
        }
        else
        {
            targets = (view.Military.OwnSquadrons ?? new List<SquadronCompleteState>())
                .Where(s => s != null && s.OwnerEmpireIndex == seat && s.SquadronGuid != 0UL)
                .ToList();
        }

        var suffix = new StringBuilder();
        var telemetry = new StringBuilder();
        bool compactMultiSquadron = token == null && targets.Count >= 2;
        foreach (var sq in targets)
        {
            string detail = FormatOwnSquadronTelemetryDetail(sq, compact: compactMultiSquadron);
            if (detail.Length > 0)
                telemetry.AppendLine($"- `squadronId={sq.SquadronGuid}`: {detail}");
        }
        if (telemetry.Length > 0)
        {
            suffix.AppendLine("\n### Own Squadron Stealth, Airfield & Patrol Queue Telemetry");
            suffix.Append(telemetry.ToString().TrimEnd());
        }

        bool showNuclearPreviewHint =
            (view.Military.MissileSiloTileIndices?.Count > 0) ||
            targets.Any(s => s.Units != null && s.Units.Any(u => u != null && FieldOperationRules.TagMatches(u, "nuclear_strike")));
        if (showNuclearPreviewHint && targets.Count > 0)
        {
            suffix.AppendLine();
            suffix.Append("Nuclear readiness preview: `view_panel(tab=\"military\", targetId=\"nuclear:<squadronId>[:<x>,<y>]\")` (read-only per-unit & live-visible target tile check).");
        }

        AppendActiveNuclearStrikesSection(suffix, view, focusUnitIds);
        AppendOwnStrikeReportsSection(suffix, view, focusSquadronGuid);

        if (suffix.Length == 0) return rendered;
        return rendered + suffix.ToString();
    }

    public static void AppendActiveNuclearStrikesSection(
        StringBuilder sb, EmpireCompleteHumanView? view, HashSet<ulong>? filterOwnLauncherUnits = null)
    {
        if (sb == null || view?.Meta == null || view.Meta.EmpireIndex < 0 || view.Military?.ActiveNuclearStrikes == null)
            return;

        int seat = view.Meta.EmpireIndex;
        var rows = new List<NuclearStrikeDto>();
        foreach (var ns in view.Military.ActiveNuclearStrikes)
        {
            if (!ActionAvailabilityEvaluator.IsAllocatedNuclearStrike(ns))
                continue;
            bool isOwnParty = ns.InstigatorEmpireIndex == seat || ns.TargetEmpireIndex == seat;
            if (!isOwnParty && view.Map?.HexTilesIncluded == true &&
                FieldOperationRules.Visible(view, ns.TargetTileIndex) == null)
                continue;
            if (filterOwnLauncherUnits != null &&
                (ns.InstigatorEmpireIndex != seat ||
                 !ns.OwnLauncherUnitGuid.HasValue ||
                 !filterOwnLauncherUnits.Contains(ns.OwnLauncherUnitGuid.Value)))
                continue;
            rows.Add(ns);
        }

        if (rows.Count == 0) return;

        sb.AppendLine("\n"+NuclearHeading(view,rows));
        for (int i = 0; i < rows.Count; i++)
        {
            var ns = rows[i];
            if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))
                sb.Append(NuclearStatusLine(view,ns,false));
            else
            {
                string extraPart = FormatNuclearStrikeMetadataSuffix(ns, seat);
                sb.Append(
                    $"- **Nuclear Strike**: Instigator=E{ns.InstigatorEmpireIndex} -> Target=E{ns.TargetEmpireIndex} @ ({ns.TargetColumn},{ns.TargetRow}) | " +
                    $"Radius=`{ns.Radius}`, Launched=`T{ns.TurnLaunched}`, Detonates=`T{ns.TurnToTrigger}`{extraPart}");
            }
            if (i + 1 < rows.Count) sb.AppendLine();
        }
    }

    // Allocation proves only that the row exists. A canceled row can still be
    // published, and an unreadable cancellation flag is not a negative reading.
    private static bool ScheduledStrike(EmpireCompleteHumanView v,NuclearStrikeDto row) =>
        row.IsCanceled==false && row.TurnLaunched>=0 && row.TurnLaunched<=v.Meta.Turn &&
        row.TurnToTrigger>v.Meta.Turn && row.TurnToTrigger<int.MaxValue;

    private static string NuclearHeading(EmpireCompleteHumanView v,List<NuclearStrikeDto> rows)
    {
        const string title="### Active Nuclear Strikes";
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20))return title;
        int scheduled=rows.Count(row=>ScheduledStrike(v,row));
        return scheduled==0?"### Nuclear Strike Reports":scheduled==rows.Count?title:title+" and other reports";
    }

    internal static string NuclearStatusLine(EmpireCompleteHumanView v,NuclearStrikeDto row,bool brief)
    {
        string Side(int index)=>DiplomaticViewerRules.KnowsMajor(v.Meta,index)?$"E{index}":"unknown";
        string Turn(int turn)=>turn is >=0 and <int.MaxValue?$"T{turn}":"unknown";
        bool canceled=row.IsCanceled==true;
        string label=canceled?"CANCELED":ScheduledStrike(v,row)?"IN PROGRESS":"REPORT";
        string schedule=canceled?"former schedule":"scheduled";
        string caveat=canceled?"":row.IsCanceled==null?", cancellation unknown":ScheduledStrike(v,row)?"":", outcome unknown";
        string start=brief?"":$"launched {Turn(row.TurnLaunched)}, ";
        string metadata=brief?"":FormatNuclearStrikeMetadataSuffix(row,v.Meta.EmpireIndex);
        return $"- **[NUCLEAR STRIKE {label}]** {Side(row.InstigatorEmpireIndex)} -> {Side(row.TargetEmpireIndex)} "+
            $"@ ({row.TargetColumn},{row.TargetRow}) Radius=`{row.Radius}` ({start}{schedule} {Turn(row.TurnToTrigger)}{caveat}){metadata}";
    }

    internal static string FormatNuclearStrikeMetadataSuffix(NuclearStrikeDto ns, int seat)
    {
        var details = new List<string>(4);
        // Strictly render OwnLauncherUnitGuid only when this viewer is the instigator.
        if (ns.InstigatorEmpireIndex == seat && ns.OwnLauncherUnitGuid is ulong launcherGuid && launcherGuid != 0UL)
            details.Add($"OwnLauncherUnitId=`{launcherGuid}`");
        if (ns.IsFirst.HasValue)
            details.Add($"IsFirst=`{ns.IsFirst.Value}`");
        if (ns.IsFirstCapital.HasValue)
            details.Add($"IsFirstCapital=`{ns.IsFirstCapital.Value}`");
        if (ns.IsCanceled.HasValue)
            details.Add($"IsCanceled=`{ns.IsCanceled.Value}`");
        return details.Count > 0 ? " | " + string.Join(", ", details) : string.Empty;
    }

    public static void AppendOwnStrikeReportsSection(
        StringBuilder sb, EmpireCompleteHumanView? view, ulong? filterFormationGuid = null)
    {
        if (sb == null || view?.Meta == null || view.Meta.EmpireIndex < 0 || view.Military?.OwnStrikeReports == null)
            return;

        int worldW = view.Meta.WorldWidth;
        var rows = PlayerMissionReports.Visible(view)
            .Where(r => !filterFormationGuid.HasValue || (r.AsInitiator && r.OwnFormation == filterFormationGuid.Value))
            .ToList();
        if (rows.Count == 0) return;

        sb.AppendLine("\n### Own Strike Reports");
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            string role = r.AsInitiator ? "Initiator" : "Victim";
            string coord = worldW > 0 ? $"({r.TileIndex % worldW},{r.TileIndex / worldW})" : $"tile={r.TileIndex}";
            var parts = new List<string>(11);
            if (r.AsInitiator && r.OwnFormation != 0UL)
                parts.Add($"Formation=`{r.OwnFormation}`");
            if (r.AsInitiator && r.OwnUnitIds is { Count: > 0 })
                parts.Add($"Units=[{string.Join(",", r.OwnUnitIds)}]");
            if (r.WasInDogfight.HasValue)
                parts.Add($"WasInDogfight=`{r.WasInDogfight.Value}`");
            if (r.AsInitiator)
            {
                parts.Add($"OwnAirLosses=`{r.OwnAirLosses}`");
            }
            else
            {
                string land = r.OwnLandLosses.HasValue ? r.OwnLandLosses.Value.ToString(CultureInfo.InvariantCulture) : "unknown";
                string naval = r.OwnNavalLosses.HasValue ? r.OwnNavalLosses.Value.ToString(CultureInfo.InvariantCulture) : "unknown";
                string dist = r.OwnDistrictLosses.HasValue ? r.OwnDistrictLosses.Value.ToString(CultureInfo.InvariantCulture) : "unknown";
                parts.Add($"OwnLosses(Land=`{land}`, Naval=`{naval}`, Air=`{r.OwnAirLosses}`, Districts=`{dist}`)");
            }
            if (r.OwnHealthLostExact.HasValue)
                parts.Add($"OwnHealthLost=`{FormatSquadronExact(r.OwnHealthLostExact)}`");
            if (r.OwnCombatStrengthLostExact.HasValue)
                parts.Add($"OwnCombatStrengthLost=`{FormatSquadronExact(r.OwnCombatStrengthLostExact)}`");
            if (r.OwnLostCitiesCount.HasValue)
                parts.Add($"OwnLostCities=`{r.OwnLostCitiesCount.Value}`");
            if (r.OwnLostTerritoriesCount.HasValue)
                parts.Add($"OwnLostTerritories=`{r.OwnLostTerritoriesCount.Value}`");
            if (r.OwnLostTradeRoadsCount.HasValue)
                parts.Add($"OwnLostTradeRoads=`{r.OwnLostTradeRoadsCount.Value}`");
            string wsGain = r.OwnWarSupportGainExact.HasValue
                ? FormatSquadronSignedExact(r.OwnWarSupportGainExact)
                : (r.OwnWarSupportGain is float ws && float.IsFinite(ws)
                    ? ws.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture)
                    : "unknown");
            parts.Add($"OwnWarSupportGain=`{wsGain}`");

            sb.Append($"- **{role}** `{CleanSquadronToken(r.Action)}` @ {coord} | {string.Join(", ", parts)}");
            if (i + 1 < rows.Count) sb.AppendLine();
        }
    }

    public static void AppendBattleExternalSupportDetails(StringBuilder sb, BattleCompleteState? battle, int viewerEmpireIndex)
    {
        if (sb == null ||
            battle?.Report is not { Available: true, SupportRosterAvailable: true } report ||
            report.ExternalSupports == null ||
            viewerEmpireIndex < 0)
        {
            return;
        }

        var entries = new List<string>();
        foreach (var support in report.ExternalSupports)
        {
            if (support == null || support.EmpireIndex != viewerEmpireIndex || !support.IsVisibleToViewer)
                continue;
            bool hasName = !string.IsNullOrWhiteSpace(support.EntityName);
            bool hasHealth = support.HealthRatio.HasValue;
            if (!hasName && !hasHealth) continue;

            string kind = support.IsSquadron ? "squadronId=" : "armyId=";
            string type = string.IsNullOrWhiteSpace(support.SupportType) ? "ExternalSupport" : CleanSquadronToken(support.SupportType);
            string namePart = hasName ? $" Name={MapIdentity.Name(support.EntityName)}" : string.Empty;
            string hpPart = support.HealthRatio is float hp && float.IsFinite(hp) && hp >= 0f && hp <= 1f
                ? $"{ViewerUnitFacts.Number(hp * 100f)}%"
                : "unknown";
            entries.Add($"{type} {kind}{support.EntityGuid}{namePart} (HP={hpPart})");
        }

        if (entries.Count > 0)
            sb.AppendLine($"  - **External Support Details**: {string.Join("; ", entries)}");
    }

    private sealed class GroupedSquadronUnitRow
    {
        public string Label { get; init; } = string.Empty;
        public string Hp { get; init; } = "Unknown";
        public string Movement { get; init; } = "Unknown";
        public string Patrol { get; init; } = "Unknown";
        public string Strength { get; init; } = "Unknown";
        public string AntiAir { get; init; } = string.Empty;
        public string Range { get; init; } = "Unknown";
        public string Vision { get; init; } = "Unknown";
        public string Upkeep { get; init; } = "Unknown";
        public string Veterancy { get; init; } = "Unknown";
        public string Xp { get; init; } = "Unknown";
        public string Ops { get; init; } = string.Empty;
        public List<UnitCompleteState> Units { get; } = new();
    }

    /// <summary>
    /// Collapses identical aircraft units inside one squadron (same definition, HP, movement,
    /// strength, anti-air, range, vision, upkeep, veterancy, XP, patrol/flight state, and operations)
    /// into a single row listing all exact <c>unitIds</c>, while keeping damaged or otherwise distinct
    /// aircraft on separate rows.
    /// </summary>
    private static void AppendGroupedSquadronUnits(StringBuilder sb, SquadronCompleteState s, bool compact = false)
    {
        if (sb == null || s?.Units == null || s.Units.Count == 0)
            return;

        var groups = new List<GroupedSquadronUnitRow>(s.Units.Count);
        var lookup = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var u in s.Units)
        {
            if (u == null) continue;
            string label = OfficialEnglishLocalization.FormatDefinitionLabel(u.LocalizedName, u.DefinitionName);
            string hp = OperationNumber(u.HealthRatio * 100f);
            string movement = u.HasMovementReading()
                ? ViewerUnitFacts.Measure(u.MovementRatioExact * 100m, u.MovementRatio * 100f) + "%"
                : "Unknown";
            string patrol = u.IsPatrolling?.ToString() ?? "Unknown";
            string strength = ViewerUnitFacts.Measure(u.CombatStrengthExact, u.CombatStrength);
            string antiAir = u.AntiAirCombatStrengthExact.HasValue || u.AntiAirCombatStrength.HasValue
                ? ViewerUnitFacts.Measure(u.AntiAirCombatStrengthExact, u.AntiAirCombatStrength)
                : string.Empty;
            string range = OperationNumber(u.AttackRange);
            string vision = OperationNumber(u.VisionRange);
            string upkeep = ViewerUnitFacts.Measure(u.UpkeepExact, u.Upkeep);
            string veterancy = OperationNumber(u.VeterancyLevel);
            string xp = OperationNumber(u.Experience);
            string ops = UnitOperations(u);

            string key = string.Join("\x1F",
                u.DefinitionName ?? string.Empty,
                u.LocalizedName ?? string.Empty,
                hp, movement, patrol, strength, antiAir, range, vision, upkeep, veterancy, xp, ops);

            if (lookup.TryGetValue(key, out int idx))
            {
                groups[idx].Units.Add(u);
            }
            else
            {
                lookup[key] = groups.Count;
                var row = new GroupedSquadronUnitRow
                {
                    Label = label,
                    Hp = hp,
                    Movement = movement,
                    Patrol = patrol,
                    Strength = strength,
                    AntiAir = antiAir,
                    Range = range,
                    Vision = vision,
                    Upkeep = upkeep,
                    Veterancy = veterancy,
                    Xp = xp,
                    Ops = ops
                };
                row.Units.Add(u);
                groups.Add(row);
            }
        }

        foreach (var g in groups)
        {
            string aaPart = g.AntiAir.Length > 0 ? $", AntiAir={g.AntiAir}" : string.Empty;
            string stats;
            if (compact)
            {
                string patrolPart = string.Equals(g.Patrol, "False", StringComparison.OrdinalIgnoreCase) ? string.Empty : $", Patrol={g.Patrol}";
                string vetPart = string.Equals(g.Veterancy, "0", StringComparison.Ordinal) && string.Equals(g.Xp, "0", StringComparison.Ordinal)
                    ? string.Empty : $", Vet={g.Veterancy}, XP={g.Xp}";
                stats = $"HP={g.Hp}%, Mov={g.Movement}{patrolPart}, Str={g.Strength}{aaPart}, Range={g.Range}, Vision={g.Vision}, Upkeep={g.Upkeep}{vetPart}";
            }
            else
            {
                stats =
                    $"HP={g.Hp}%, Movement={g.Movement}, Patrol={g.Patrol}, " +
                    $"Str={g.Strength}{aaPart}, Range={g.Range}, Vision={g.Vision}, " +
                    $"Upkeep={g.Upkeep}, Veterancy={g.Veterancy}, XP={g.Xp}";
            }
            if (g.Units.Count == 1)
            {
                sb.AppendLine($"- unitId={g.Units[0].UnitGuid} {g.Label} {stats}");
            }
            else
            {
                string ids = string.Join(", ", g.Units.Select(x => x.UnitGuid?.ToString(CultureInfo.InvariantCulture) ?? "?"));
                sb.AppendLine($"- {g.Units.Count}x {g.Label} [unitIds: {ids}] | {stats}");
            }
            sb.AppendLine("  " + g.Ops);
        }
    }

    private static void AppendActiveBattlesSection(StringBuilder sb, EmpireCompleteHumanView view, bool compactOverview, bool highCapacity = false, bool replyOnly = false)
    {
        var mil = view.Military;
        if (mil.ActiveBattles.Count == 0) return;

        sb.AppendLine(BattleTurnPause.OnlyPausedParticipants(view) ? "### Active Battles (your battles paused)" :
            mil.ActiveBattles.Any(b => TacticalGuard.Participant(b, view.Meta.EmpireIndex)) ? "### Active Battles (`battle_command` / `siege_command`)"
            : mil.ActiveBattles.All(b => ObservedThirdPartyBattle(view, b))
                ? "### Observed battles (third party, no control)" : "### Visible battles (control unconfirmed)");
        foreach (var b in mil.ActiveBattles)
        {
            if (b.BattleGuid == 0)
            {
                if (ObservedThirdPartyBattle(view, b))
                    sb.AppendLine("- " + FormatObserverThirdPartyBattleLine(b, view, highCapacity));
                continue;
            }
            string coordTag = FormatBattleCoordTag(b, view);
            string visibleUnitsTag = FormatVisibleBattleUnitsTag(b, full: !compactOverview || highCapacity, view: view);
            string confirmTag = FormatOwnConfirmation(b, view);
            string? ownRetreat = view.Meta.EmpireIndex < 0 ? null :
                view.Meta.EmpireIndex == b.AttackerEmpireIndex ? b.AttackerRetreatFailures :
                view.Meta.EmpireIndex == b.DefenderEmpireIndex ? b.DefenderRetreatFailures : null;
            string retreatTag = string.IsNullOrWhiteSpace(ownRetreat)
                ? ""
                : (string.Equals(ownRetreat.Trim(), "Invalid", StringComparison.OrdinalIgnoreCase)
                    ? ", YourRetreatFlags=`Invalid` (retreat not permitted in current battle state/role)"
                    : $", YourRetreatFlags=`{ownRetreat}`");
            bool paused = BattleTurnPause.Current(view,b);
            string battleTypeDisplay = string.IsNullOrWhiteSpace(b.BattleType) ? "Unknown" : b.BattleType;
            sb.AppendLine($"- **`battleId={b.BattleGuid}`**{coordTag} | Type=`{battleTypeDisplay}`, State=`{b.BattleState}`, Finished=`{b.IsFinished}`, Attacker={OfficialEnglishLocalization.FormatEmpireActorLabel(view, b.AttackerEmpireIndex)} vs Defender={OfficialEnglishLocalization.FormatEmpireActorLabel(view, b.DefenderEmpireIndex)}, {FormatBattleRoundTag(b)}{confirmTag}{visibleUnitsTag}{retreatTag}{FormatOwnBattleUnitActionFlags(b, view.Meta.EmpireIndex, paused)}");
            foreach (string reportLine in V065FollowupRenderFacts.BuildBattleReportPanelLines(b, view, highCapacity: highCapacity))
                sb.AppendLine(reportLine);
            AppendBattleExternalSupportDetails(sb, b, view.Meta.EmpireIndex);
            if (CanInspectBattleTurn(b, view.Meta.EmpireIndex)) sb.AppendLine(paused ? $"  - Roster: battle:{b.BattleGuid}:roster." : $"  - Own unit turns in `view_panel(tab=\"military\", targetId=\"battle:{b.BattleGuid}\")`.");
            string commandHint = replyOnly && TacticalGuard.AllyReinforcementCandidate(b, view.Meta.EmpireIndex)
                ? $"Ally reinforcement candidate (not a participant). Inspect battle:{b.BattleGuid}:join:<armyId>:<tile>. Reinforcement orders are unavailable in this reply."
                : FormatBattleCommandRoutingHint(b, view);
            if (!string.IsNullOrEmpty(commandHint))
                sb.AppendLine($"  - {commandHint}");
        }
    }

    private static string FormatCompactArmyMpDisplay(float? mpRatio, float? speedReading)
    {
        if (mpRatio is not (>= 0 and <= 1) || speedReading is not float speed || !float.IsFinite(speed) || speed < 0)
            return "Unknown";
        float clamped = mpRatio.Value;
        float mpLeft = clamped * speed;
        return mpLeft > 0f && mpLeft < 0.05f
            ? FractionalMove(mpLeft,speed,true)
            : FormattableString.Invariant($"{mpLeft:0.#}/{speed:0.#}({RemainingShare(clamped)}%)");
    }

    private static string FormatCompactOwnArmyFlags(ArmyCompleteState a, string goToStr, string goToTurn)
    {
        var sb = new StringBuilder(64);
        if (a.IsAutoExplore == true)
            sb.Append(", AutoExplore=True");
        else if (a.IsAutoExplore == null)
            sb.Append(", AutoExplore=Unknown");
        if (goToStr!="None")
            sb.Append($", MultiTurnGoTo={goToStr}{goToTurn}");
        string readiness = ArmyReadinessOptions.VisibleCompact(a);
        if (readiness.Length > 0)
            sb.Append(readiness);
        return sb.ToString();
    }

    private static string FormatCompactForeignPreflightTag(ArmyCompleteState? foreignArmy)
    {
        if (!V065RenderFacts.HasAttackPreflightFacts(foreignArmy))
            return string.Empty;
        var details = new List<string>(4);
        if (foreignArmy!.CanBeAttackedByViewer is bool attackable) details.Add($"CanAtk={attackable}");
        if (foreignArmy.IsAtWarWithViewer == true) details.Add("AtWar");
        if (foreignArmy.IsAdjacentToViewerArmy is bool adjacent) details.Add($"Adj={adjacent}");
        if (foreignArmy.MinDistanceToOwnArmy >= 0) details.Add($"d={foreignArmy.MinDistanceToOwnArmy}");
        string detailTag = details.Count > 0 ? $"({string.Join(",", details)})" : string.Empty;
        if (foreignArmy.CanBeAttackPreviewTarget == true)
            return $"Atk=CANDIDATE{detailTag}";
        string reason = foreignArmy.AttackPreviewUnavailableReason?.Trim() ?? string.Empty;
        if (foreignArmy.CanBeAttackPreviewTarget == false)
        {
            if (reason.Length > 0)
            {
                string body = details.Count > 0 ? $"{reason},{string.Join(",", details)}" : reason;
                return $"Atk=BLOCKED({body})";
            }
            return $"Atk=UNKNOWN{detailTag}";
        }
        return $"Atk=Unpreviewed{detailTag}";
    }

    private static string FormatObserverThirdPartyBattleLine(BattleCompleteState b, EmpireCompleteHumanView view, bool highCapacity = false)
    {
        string line = FormatBattleTelemetryLine(b, view, highCapacity);
        const string obsSuffix = ". Observation only.";
        if (line.EndsWith(obsSuffix, StringComparison.Ordinal))
            return line[..^obsSuffix.Length] + " — observer-only third-party battle; no battle:<id> tactical panel.";
        return line.Length > 0
            ? $"{line} (observer-only third-party battle; no battle:<id> tactical panel)"
            : string.Empty;
    }

    private static string FormatVisibleStrikeSiteLine(EmpireCompleteHumanView view, VisibleStrikeSite s, int worldW)
    {
        string coord = $"({s.TileIndex % worldW},{s.TileIndex / worldW})";
        if (!string.Equals(s.Kind, "Roundhouse", StringComparison.Ordinal))
        {
            return $"- Visible {s.Kind} {coord}" +
                (s.MinorEmpireIndex is int minorOwner ? $" E{minorOwner}" : string.Empty);
        }

        var hex = FieldIdentity.Visible(view, s.TileIndex);
        if (hex == null || hex.TerritoryIndex < 0)
            return $"- Visible Roundhouse {coord} (Trade Node — bombard/ransack disrupts trade routes)";

        var matchingTerrs = (view.Map?.ExploredTerritories ?? Enumerable.Empty<TerritoryCompleteState>())
            .Where(t => t != null && t.TerritoryIndex == hex.TerritoryIndex)
            .Take(2)
            .ToList();
        var terr = matchingTerrs.Count == 1 ? matchingTerrs[0] : null;
        string ownerTag;
        if (terr?.OwnerEmpireIndex is int owner)
        {
            if (owner < 0)
                ownerTag = "Unclaimed";
            else if (owner == view.Meta.EmpireIndex)
                ownerTag = $"Owner=E{owner} (YOU)";
            else if (DiplomaticViewerRules.KnowsMajor(view.Meta, owner))
                ownerTag = $"Owner=E{owner}";
            else if ((view.Meta.NumberOfMajorEmpires <= 0 || owner >= view.Meta.NumberOfMajorEmpires) &&
                     view.Diplomacy?.KnownMinorFactions?.Any(m => m != null && m.MinorEmpireIndex == owner) == true)
                ownerTag = $"Owner=E{owner}";
            else
                ownerTag = "Owner=Unknown";
        }
        else
        {
            ownerTag = "Owner=Unknown";
        }

        return $"- Visible Roundhouse {coord} Terr#{hex.TerritoryIndex} ({ownerTag}; Trade Node — bombard/ransack disrupts trade routes)";
    }
}
