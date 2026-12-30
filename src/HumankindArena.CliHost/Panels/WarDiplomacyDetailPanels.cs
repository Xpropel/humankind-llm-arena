using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class WarDiplomacyDetailPanels
{
    private static string Num(decimal v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Signed(decimal v) => v.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture);

    private static readonly Regex MoraleAnyMarkupTagRegex = new(
        @"</?[A-Za-z][A-Za-z0-9_-]*(?:=[^>\r\n]*)?\s*/?>",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex MoraleWhitespaceRegex = new(
        @"\s+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string CleanMoraleLabel(string? raw, string code)
    {
        if (string.IsNullOrWhiteSpace(raw)) return code;
        string cleaned = LateTelemetryInlineSummaries.CleanNativeMarkup(raw);
        cleaned = MoraleAnyMarkupTagRegex.Replace(cleaned, string.Empty);
        cleaned = V065RenderFacts.SanitizeRenderedText(cleaned, out _);
        cleaned = MoraleWhitespaceRegex.Replace(cleaned, " ").Trim();
        return cleaned.Length == 0 ? code : cleaned;
    }

    private static string SafeLabel(string? raw, string code) => CleanMoraleLabel(raw, code);

    public static string FormatWarScoreBreakdownPanel(
        EmpireCompleteHumanView view, MajorDiplomaticRelationDto rel, DiplomaticDetailResponse detail)
    {
        var sb = new StringBuilder(1024);
        int me = view.Meta.EmpireIndex;
        int peer = rel.OtherEmpireIndex;
        sb.AppendLine($"## Direct War Score Breakdown: YOU (E{me}) vs E{peer} (Turn {view.Meta.Turn}, Frame {detail.SandboxFrame})");
        AppendWarScoreSide(sb, view, rel, $"Your War Score (E{me} against E{peer})", detail.MyWarScore!, me, peer);
        AppendWarScoreSide(sb, view, rel, $"Opponent War Score (E{peer} against E{me})", detail.TheirWarScore!, peer, me);
        sb.AppendLine("*War Score rule*: Combat wins, unit kills, ransacks, and captured outposts shift War Support (not War Score); War Score sums strictly Captured Enemy City Territories, Ongoing Demands, and Previous White Peace × WarScoreGlobalMultiplier.");
        sb.AppendLine("Read only. Engine RequestWarScoreBreakdown reports Ongoing Demands, Captured Enemy City Territories, Previous White Peace, and WarScoreGlobalMultiplier. Refresh after changes.");
        return sb.ToString().TrimEnd();
    }

    private static void AppendWarScoreSide(
        StringBuilder sb,
        EmpireCompleteHumanView view,
        MajorDiplomaticRelationDto rel,
        string heading,
        WarScoreSideBreakdownDto side,
        int fallbackEmpireIndex,
        int fallbackOpponentIndex)
    {
        sb.AppendLine($"### {heading}");
        string totalScore = side.TotalWarScoreExact.HasValue ? Num(side.TotalWarScoreExact.Value) : "unknown";
        sb.AppendLine($"- Total War Score: `{totalScore}`");
        if (side.WarScoreGlobalMultiplierExact.HasValue)
            sb.AppendLine($"- War Score Global Multiplier: `x{Num(side.WarScoreGlobalMultiplierExact.Value)}`");
        var lines = new List<string>(5);
        if (side.MoralExact > 0m) lines.Add($"War Support: `{Num(side.MoralExact)}`");
        if (side.MoralAtWarStartExact > 0m) lines.Add($"War Support at War Start: `{Num(side.MoralAtWarStartExact)}`");
        if (side.FromDemandsExact > 0m || side.DemandsCount > 0)
        {
            int sideEmpire = side.EmpireIndex >= 0 ? side.EmpireIndex : fallbackEmpireIndex;
            int sideOpponent = side.OpponentEmpireIndex >= 0 ? side.OpponentEmpireIndex : fallbackOpponentIndex;
            string demandDetail = FormatOngoingDemandsDetail(view, rel, sideEmpire, sideOpponent, side.DemandsCount);
            lines.Add($"Ongoing Demands: `{Num(side.FromDemandsExact)}` ({demandDetail})");
        }
        if (side.FromCapturedCitiesExact > 0m || side.CapturedCityTerritoriesCount > 0)
            lines.Add($"Captured Enemy City Territories: `{Num(side.FromCapturedCitiesExact)}` (`{side.CapturedCityTerritoriesCount}` territory(ies))");
        if (side.FromPreviousWhitePeaceExact > 0m)
            lines.Add($"Previous White Peace Bonus: `{Num(side.FromPreviousWhitePeaceExact)}`");
        if (lines.Count == 0)
        {
            if (side.TotalWarScoreExact == 0m)
                sb.AppendLine("- Breakdown components: all engine-reported buckets are `0` (Ongoing Demands=`0` [`0` demand(s)], Captured Enemy City Territories=`0` [`0` territory(ies)], Previous White Peace=`0`).");
            else if (side.TotalWarScoreExact.HasValue)
                sb.AppendLine("- Breakdown components: none (> 0) — all engine-reported buckets are `0` (Ongoing Demands=`0`, Captured Enemy City Territories=`0`, Previous White Peace=`0`; total not itemized by RequestWarScoreBreakdown).");
            else
                sb.AppendLine("- Breakdown components: none (> 0)");
        }
        else
            foreach (string line in lines) sb.AppendLine($"- {line}");
    }

    private static string FormatOngoingDemandsDetail(
        EmpireCompleteHumanView view,
        MajorDiplomaticRelationDto rel,
        int initiatorEmpireIndex,
        int targetEmpireIndex,
        int engineDemandsCount)
    {
        var entries = new List<string>();
        if (view?.Diplomacy?.Demands != null && initiatorEmpireIndex >= 0 && targetEmpireIndex >= 0)
        {
            var bilateral = EnginePanelInspector.ViewerDemandRows(view, rel.OtherEmpireIndex)
                .Where(d => d.InitiatorEmpireIndex == initiatorEmpireIndex && d.TargetEmpireIndex == targetEmpireIndex)
                .ToList();
            if (engineDemandsCount > 0 && bilateral.Count > engineDemandsCount)
            {
                var liveOnly = bilateral.Where(EnginePanelInspector.IsLiveDemandTerm).ToList();
                if (liveOnly.Count > 0) bilateral = liveOnly;
            }
            foreach (var d in bilateral)
            {
                string terms = EnginePanelInspector.FormatGrievanceOrDemandGainSummary(
                    d.TargetGainType, d.TargetGainParamName, d.TargetTerritoryIndex,
                    d.MoneyValue, view, d.GrievanceType, moneyValueExact: d.MoneyValueExact);
                string quote=EnginePanelInspector.DemandQuote(view,d);
                string costPart = quote!="unknown" ? $", WarScoreCost=`{quote}`" : string.Empty;
                string countPart = d.GrievanceCount > 1 ? $", Grievances=`{d.GrievanceCount}`" : string.Empty;
                string typeLabel = string.IsNullOrWhiteSpace(d.GrievanceType) ? "Demand" : d.GrievanceType;
                entries.Add($"Demand#{DemandIdentity.Label(d)} `{typeLabel}` — {terms}{countPart}{costPart}");
            }
        }

        if (entries.Count == 0 && view?.Diplomacy?.Grievances != null && initiatorEmpireIndex >= 0 && targetEmpireIndex >= 0)
        {
            var linked = view.Diplomacy.Grievances
                .Where(g => g != null && g.LinkedDemandIndex >= 0 &&
                    g.AggrievedEmpireIndex == initiatorEmpireIndex &&
                    g.OffenderEmpireIndex == targetEmpireIndex &&
                    DiplomaticViewerRules.CanReadGrievance(view, g))
                .ToList();
            foreach (var g in linked)
            {
                string terms = EnginePanelInspector.FormatGrievanceOrDemandGainSummary(
                    g.TargetGainType, g.TargetGainParamName, g.TargetTerritoryIndex,
                    g.MoneyValue, view, g.GrievanceType, moneyValueExact: g.MoneyValueExact);
                string typeLabel = string.IsNullOrWhiteSpace(g.GrievanceType) ? "Grievance" : g.GrievanceType;
                entries.Add($"Demand#{g.LinkedDemandIndex} `{typeLabel}` — {terms}");
            }
        }

        string countHeader = $"`{engineDemandsCount}` demand(s)";
        if (entries.Count == 0)
            return $"{countHeader}; individual demand rows not itemized in diplomacy snapshot";
        int unlisted = Math.Max(0, engineDemandsCount - entries.Count);
        string unlistedSuffix = unlisted > 0 ? $"; +{unlisted} additional demand(s) not listed in snapshot" : string.Empty;
        return $"{countHeader}: [{string.Join("; ", entries)}{unlistedSuffix}]";
    }

    public static string FormatMoraleBreakdownPanel(
        EmpireCompleteHumanView view, MajorDiplomaticRelationDto rel, DiplomaticDetailResponse detail)
    {
        var sb = new StringBuilder(2048);
        int me = view.Meta.EmpireIndex;
        int peer = rel.OtherEmpireIndex;
        sb.AppendLine($"## War Support Breakdown: YOU (E{me}) <-> E{peer} (State={rel.DiplomaticState}, Turn {view.Meta.Turn}, Frame {detail.SandboxFrame})");
        AppendMoraleSide(sb, $"Your War Support toward E{peer} (E{me})", detail.MyMorale!, rel, isViewerSide: true);
        AppendMoraleSide(sb, $"Opponent War Support toward YOU (E{peer})", detail.TheirMorale!, rel, isViewerSide: false);
        sb.AppendLine("Read only. Shows exact bilateral gauges for E" + me + " and E" + peer + " (no liege substitution).");
        return sb.ToString().TrimEnd();
    }

    private static void AppendMoraleSide(
        StringBuilder sb, string heading, MoraleSideBreakdownDto side, MajorDiplomaticRelationDto rel, bool isViewerSide)
    {
        sb.AppendLine($"### {heading}");
        string sideLabel = isViewerSide ? "Your" : "Opponent";
        string affinityNote = side.BonusDefaultMoraleFromAffinityExact != 0m
            ? $" (Base=`{Num(side.DefaultMoraleExact - side.BonusDefaultMoraleFromAffinityExact)}`, AffinityBonus=`{Signed(side.BonusDefaultMoraleFromAffinityExact)}`)"
            : string.Empty;
        sb.AppendLine($"- {sideLabel} Current War Support: `{Num(side.MoraleExact)}/{Num(side.MaxMoraleExact)}` | Base Equilibrium (after ideologies/traits): `{Num(side.DefaultMoraleExact)}`{affinityNote}");
        if (isViewerSide)
        {
            var viewerFlags = new List<string>(2);
            if (rel.IsDefaultMoralActive.HasValue)
                viewerFlags.Add($"DefaultEquilibriumActive=`{rel.IsDefaultMoralActive.Value}`");
            if (rel.LowMoralNotificationThresholdExact.HasValue)
                viewerFlags.Add($"LowWarSupportAlertThreshold=`{Num(rel.LowMoralNotificationThresholdExact.Value)}`");
            if (viewerFlags.Count > 0)
                sb.AppendLine($"- Bilateral Equilibrium Flags: {string.Join(" | ", viewerFlags)}");

            var myParts = new List<string>(4);
            decimal? myOverTime = DiplomacyNumbers.Read(null, rel.WarSupportDeltaOverTime, signed: true);
            decimal? myInstant = rel.CurrentInstantMoraleDelta ?? DiplomacyNumbers.Read(null, rel.WarSupportDeltaInstant, signed: true);
            decimal? myMax = rel.WarSupportMaximum > 0f
                ? DiplomacyNumbers.Read(null, rel.WarSupportMaximum, signed: false)
                : null;
            if (rel.WarSupportMaximum > 0f)
                myParts.Add($"YourMax=`{rel.WarSupportMaximum.Value.ToString("R", CultureInfo.InvariantCulture)}`");
            if (rel.WarSupportDeltaOverTime.HasValue)
                myParts.Add($"YourDeltaOverTime=`{rel.WarSupportDeltaOverTime.Value.ToString("+0.0##;-0.0##;0.0", CultureInfo.InvariantCulture)}/t`");
            if (rel.WarSupportDeltaInstant.HasValue)
                myParts.Add($"YourDeltaInstant=`{rel.WarSupportDeltaInstant.Value.ToString("+0.0##;-0.0##;0.0", CultureInfo.InvariantCulture)}`");
            if (rel.IsAtWar == true && rel.TurnsBeforeOutOfWarSupport is float myTurns && float.IsFinite(myTurns))
            {
                string myGloss = EnginePanelInspector.FormatTurnsBeforeOutOfWarSupportGloss(
                    myTurns,
                    myOverTime ?? side.DeltaOverTimeTotalExact,
                    myInstant ?? side.DeltaInstantTotalExact,
                    myMax ?? (side.MaxMoraleExact > 0m ? side.MaxMoraleExact : null),
                    " (engine indicator)");
                myParts.Add($"YourTurnsBeforeOutOfWarSupport=`{myTurns.ToString("R", CultureInfo.InvariantCulture)}`{myGloss}");
            }
            if (myParts.Count > 0)
                sb.AppendLine($"- Your Embassy Snapshot Parity: {string.Join(", ", myParts)}");
        }
        else if (rel.IsFullyKnown == true && !DiplomaticViewerRules.PartialContact(rel))
        {
            var oppParts = new List<string>(5);
            if (rel.TheirBaseWarSupportExact.HasValue)
                oppParts.Add($"Base=`{Num(rel.TheirBaseWarSupportExact.Value)}`");
            if (rel.TheirWarSupportMaximumExact.HasValue)
                oppParts.Add($"Max=`{Num(rel.TheirWarSupportMaximumExact.Value)}`");
            if (rel.TheirWarSupportDeltaOverTimeExact.HasValue)
                oppParts.Add($"DeltaOverTime=`{Signed(rel.TheirWarSupportDeltaOverTimeExact.Value)}/t`");
            if (rel.TheirWarSupportDeltaInstantExact.HasValue)
                oppParts.Add($"DeltaInstant=`{Signed(rel.TheirWarSupportDeltaInstantExact.Value)}`");
            if (rel.TheirTurnsBeforeOutOfWarSupport is float turns && float.IsFinite(turns))
            {
                string theirGloss = EnginePanelInspector.FormatTurnsBeforeOutOfWarSupportGloss(
                    turns,
                    rel.TheirWarSupportDeltaOverTimeExact ?? side.DeltaOverTimeTotalExact,
                    rel.TheirWarSupportDeltaInstantExact ?? side.DeltaInstantTotalExact,
                    rel.TheirWarSupportMaximumExact ?? (side.MaxMoraleExact > 0m ? side.MaxMoraleExact : null),
                    " (engine indicator)");
                oppParts.Add($"TurnsBeforeOutOfWarSupport=`{turns.ToString("R", CultureInfo.InvariantCulture)}`{theirGloss}");
            }
            if (oppParts.Count > 0)
                sb.AppendLine($"- Opponent Embassy Snapshot Parity: {string.Join(", ", oppParts)}");
        }
        sb.AppendLine($"- {sideLabel} Per-Turn Delta Total: `{Signed(side.DeltaOverTimeTotalExact)}`");
        if (side.OverTimeLines.Count == 0)
            sb.AppendLine("  - None");
        else
            foreach (var row in side.OverTimeLines)
            {
                string occ = row.Occurrences.HasValue ? $" x{row.Occurrences.Value}" : string.Empty;
                sb.AppendLine($"  - `{Signed(row.ValueExact)}` `{row.InfluenceCode}`{occ}: {SafeLabel(row.Label, row.InfluenceCode)}");
            }
        sb.AppendLine($"- {sideLabel} Instant Changes Total: `{Signed(side.DeltaInstantTotalExact)}`");
        if (side.InstantLines.Count == 0)
            sb.AppendLine("  - None");
        else
            foreach (var row in side.InstantLines)
            {
                string occ = row.Occurrences.HasValue ? $" x{row.Occurrences.Value}" : string.Empty;
                sb.AppendLine($"  - `{Signed(row.ValueExact)}` `{row.InfluenceCode}`{occ}: {SafeLabel(row.Label, row.InfluenceCode)}");
            }

        bool directWar = string.Equals(rel.DiplomaticState, "War", StringComparison.OrdinalIgnoreCase);
        decimal? mult = side.MoraleDeltaMultiplierExact ??
            (isViewerSide ? DiplomacyNumbers.Read(null, rel.WarSupportMultiplier, signed: false) : null);
        if (directWar && mult is decimal m && m > 0m)
        {
            decimal combined = side.DeltaOverTimeTotalExact + side.DeltaInstantTotalExact;
            if (m != 1m)
            {
                if (combined < 0m)
                    sb.AppendLine($"- **No-Demands War-Support Scaling (`MoraleDeltaMultiplier`)**: `x{Num(m)}` applies to negative net delta (`{Signed(combined)} < 0`) while at war with no opposing active demands.");
                else
                    sb.AppendLine($"- No-Demands War-Support Multiplier (`MoraleDeltaMultiplier`): `x{Num(m)}` (inactive while net delta `{Signed(combined)} >= 0`; applies only when net delta < 0).");
            }
            else
            {
                sb.AppendLine("- No-Demands War-Support Multiplier (`MoraleDeltaMultiplier`): `x1` (neutral — no extra war-support loss scaling active; opposing active demands present or base multiplier is 1).");
            }
        }
    }

    public static string FormatSharedUnitsPanel(
        EmpireCompleteHumanView view, MajorDiplomaticRelationDto rel, DiplomaticDetailResponse detail)
    {
        var sb = new StringBuilder(1024);
        int peer = rel.OtherEmpireIndex;
        string eName = OfficialEnglishLocalization.ToPureEnglishName(rel.OtherEmpireName, $"Empire_{peer}");
        sb.AppendLine($"## Consulate Shared Units Preview: E{peer} {eName} (Turn {view.Meta.Turn}, Frame {detail.SandboxFrame})");
        var sharedAgr = rel.ConsulateAgreements?.FirstOrDefault(a =>
            a != null && a.AgreementType.Contains("Unit", StringComparison.OrdinalIgnoreCase));
        if (sharedAgr != null)
            sb.AppendLine($"- Embassy Agreement Status: `{sharedAgr.AgreementType}` (`{sharedAgr.State}`, Initiator=E{sharedAgr.InitiatorEmpireIndex})");
        var units = detail.SharedUnits?.Units;
        if (units == null || units.Count == 0)
        {
            sb.AppendLine($"- No emblematic shared units reported for E{peer}.");
        }
        else
        {
            foreach (var u in units)
            {
                string label = OfficialEnglishLocalization.FormatDefinitionLabel(u.LocalizedName, u.UnitDefinitionName);
                var tags = new List<string>(3);
                if (u.IsAir == true) tags.Add("Air");
                if (u.IsNaval == true) tags.Add("Naval");
                if (u.IsVehicle == true) tags.Add("Vehicle");
                string domain = tags.Count > 0 ? $" [{string.Join("/", tags)}]" : string.Empty;
                var stats = new List<string>(8);
                if (u.CombatStrengthExact.HasValue) stats.Add($"Str=`{Num(u.CombatStrengthExact.Value)}`");
                if (u.BaseStrengthExact.HasValue && u.BaseStrengthExact != u.CombatStrengthExact)
                    stats.Add($"BaseStr=`{Num(u.BaseStrengthExact.Value)}`");
                if (u.LandSpeedExact is decimal ls && ls > 0m) stats.Add($"LandMP=`{Num(ls)}`");
                if (u.NavalSpeedExact is decimal ns && ns > 0m) stats.Add($"NavalMP=`{Num(ns)}`");
                if (u.AttackRangeExact is decimal ar && ar > 0m) stats.Add($"Range=`{Num(ar)}`");
                if (u.VisionRangeExact is decimal vr && vr > 0m) stats.Add($"Vision=`{Num(vr)}`");
                if (u.AntiAirCombatStrengthExact is decimal aa && aa > 0m) stats.Add($"AntiAir=`{Num(aa)}`");
                if (u.UnitUpkeepExact.HasValue) stats.Add($"Upkeep=`{Num(u.UnitUpkeepExact.Value)}/t`");
                string statText = stats.Count > 0 ? " | " + string.Join(", ", stats) : string.Empty;
                sb.AppendLine($"- {label}{domain} | Available=`{u.IsAvailable}`, Prohibited=`{u.IsProhibited}`{statText}");
            }
        }
        sb.AppendLine($"Read only. Evaluated natively via RequestSharedUnitsInfo for E{peer}.");
        return sb.ToString().TrimEnd();
    }
}
