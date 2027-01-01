using System.Globalization;
using System.Text;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

public static partial class NativeEmpirePreviewPanels
{
    private static string Num(decimal? value) =>
        value.HasValue ? value.Value.ToString("0.######", CultureInfo.InvariantCulture) : "unknown";

    private static string Signed(decimal? value) =>
        value.HasValue ? value.Value.ToString("+0.######;-0.######;0", CultureInfo.InvariantCulture) : "unknown";

    private static string IntVal(int? value) =>
        value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : "unknown";

    private static string SignedInt(int? value) =>
        value.HasValue ? value.Value.ToString("+0;-0;0", CultureInfo.InvariantCulture) : "unknown";

    private static string BoolVal(bool? value) =>
        value.HasValue ? (value.Value ? "true" : "false") : "unknown";

    private static string FloatVal(float? value) =>
        value.HasValue && float.IsFinite(value.Value)
            ? value.Value.ToString("0.######", CultureInfo.InvariantCulture)
            : "unknown";

    private static string CleanInline(string raw) =>
        raw.Replace("\r\n", " ", StringComparison.Ordinal)
           .Replace('\r', ' ')
           .Replace('\n', ' ')
           .Trim();

    private static string TextVal(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? "unknown" : CleanInline(raw);

    private static string MarkupTextVal(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "unknown";
        string cleaned = LateTelemetryInlineSummaries.CleanNativeMarkup(raw);
        return cleaned.Length == 0 ? "unknown" : cleaned;
    }

    private static string ParamTextVal(string? raw) =>
        raw == null ? "unknown" : raw.Length == 0 ? "\"\"" : CleanInline(raw);

    private static string FrameVal(NativeEmpireQueryResponse resp) =>
        resp.SandboxFrame.HasValue ? resp.SandboxFrame.Value.ToString(CultureInfo.InvariantCulture) : "unknown";

    private static string TurnVal(EmpireCompleteHumanView? view) =>
        view?.Meta != null ? view.Meta.Turn.ToString(CultureInfo.InvariantCulture) : "unknown";

    private static string CityLabel(EmpireCompleteHumanView? view, ulong settlementGuid)
    {
        var city = view?.Settlements?.FirstOrDefault(s => s != null && s.SettlementGuid == settlementGuid);
        if (city != null && !string.IsNullOrWhiteSpace(city.Name))
            return $"{MapIdentity.Name(city.Name, $"Settlement_{settlementGuid}")} (`cityId={settlementGuid}`)";
        return $"`cityId={settlementGuid}`";
    }

    private static string TerritoryLabel(EmpireCompleteHumanView? view, int territoryIndex)
    {
        var terr = view?.Map?.ExploredTerritories?.FirstOrDefault(t => t != null && t.TerritoryIndex == territoryIndex);
        if (terr != null && !string.IsNullOrWhiteSpace(terr.Name))
            return $"{MapIdentity.Name(terr.Name, $"Terr#{territoryIndex}")} (`territory={territoryIndex}`)";
        return $"`territory={territoryIndex}`";
    }

    private static string ReligionLabel(EmpireCompleteHumanView? view, int religionIndex)
    {
        var rel = view?.Religion?.KnownReligions?.FirstOrDefault(r => r != null && r.ReligionIndex == religionIndex);
        return EntityNameDisplay.ReligionName(rel?.Name, religionIndex);
    }

    private static string MinorLabel(EmpireCompleteHumanView? view, int? minorIndex)
    {
        if (!minorIndex.HasValue) return "unknown";
        var minor = view?.Diplomacy?.KnownMinorFactions?.FirstOrDefault(m => m != null && m.MinorEmpireIndex == minorIndex.Value);
        if (minor != null && !string.IsNullOrWhiteSpace(minor.Name))
            return $"{MapIdentity.Name(minor.Name.Trim(), $"Minor#{minorIndex.Value}")} (`minorId={minorIndex.Value}`)";
        return $"`minorId={minorIndex.Value}`";
    }

    private static string EmpireTag(EmpireCompleteHumanView? view, int empireIndex) =>
        view?.Meta != null && empireIndex == view.Meta.EmpireIndex
            ? $"E{empireIndex} (YOU)"
            : $"E{empireIndex}";

    private static string EmpireIdOrUnknown(int? empireIndex) =>
        empireIndex.HasValue ? $"E{empireIndex.Value.ToString(CultureInfo.InvariantCulture)}" : "unknown";

    private static void AppendStringBullets(StringBuilder sb, string heading, List<string>? lines)
    {
        int count = lines != null ? lines.Count : 0;
        sb.AppendLine($"- **{heading} ({count})**:");
        if (lines == null || lines.Count == 0)
        {
            sb.AppendLine("  - None");
            return;
        }
        foreach (string line in lines)
            sb.AppendLine($"  - {MarkupTextVal(line)}");
    }

    private static void AppendBreakdownBullets(StringBuilder sb, List<NativeBreakdownLineDto>? lines)
    {
        if (lines == null || lines.Count == 0)
        {
            sb.AppendLine("- None");
            return;
        }
        foreach (var row in lines)
        {
            if (row == null) continue;
            string baseText = TextVal(row.BaseValue);
            string desc = MarkupTextVal(row.Line);
            if (desc == "unknown" &&
                !string.IsNullOrWhiteSpace(row.BaseValue) &&
                !string.Equals(row.BaseValue.Trim(), "None", StringComparison.OrdinalIgnoreCase))
            {
                desc = $"({baseText} aggregate line; engine provides no text label)";
            }
            sb.AppendLine($"- `{Signed(row.GainExact)}` | Base=`{baseText}` | {desc}");
        }
    }

    public static string Format(EmpireCompleteHumanView view, NativeEmpireQueryResponse resp)
    {
        if (resp == null)
            return "ERROR [EmpirePreviewUnavailable]: No native empire preview response.";

        string? kind = resp.Selection?.Kind;
        string raw = kind switch
        {
            EmpirePreviewChecks.SettlementOutputsKind when resp.SettlementOutputs != null =>
                FormatSettlementOutputs(view, resp, resp.SettlementOutputs),
            EmpirePreviewChecks.CityMergeLiberateKind when resp.CityMergeAndLiberate != null =>
                FormatCityMergeAndLiberate(view, resp, resp.CityMergeAndLiberate),
            EmpirePreviewChecks.ConstructiblePrereqsKind when resp.ConstructiblePrereqs != null =>
                FormatConstructiblePrereqs(view, resp, resp.ConstructiblePrereqs),
            EmpirePreviewChecks.NationalProjectCostKind when resp.NationalProjectCost != null =>
                FormatNationalProjectCost(view, resp, resp.NationalProjectCost),
            EmpirePreviewChecks.NarrativeEventKind when resp.NarrativeEvent != null =>
                FormatNarrativeEvent(view, resp, resp.NarrativeEvent),
            EmpirePreviewChecks.CulturalOsmosisKind when resp.CulturalOsmosis != null =>
                FormatCulturalOsmosis(view, resp, resp.CulturalOsmosis),
            EmpirePreviewChecks.TerraformationKind when resp.Terraformation != null =>
                FormatTerraformation(view, resp, resp.Terraformation),
            EmpirePreviewChecks.FaithReligionKind when resp.FaithAndReligion != null =>
                FormatFaithAndReligion(view, resp, resp.FaithAndReligion),
            EmpirePreviewChecks.CurrentLegacyKind when resp.CurrentLegacyTooltip != null =>
                FormatCurrentLegacy(view,resp),
            EmpirePreviewChecks.SphereMinorKind when resp.SphereAndMinor != null =>
                FormatSphereAndMinor(view, resp, resp.SphereAndMinor),
            _ => FormatExtended(view, resp)
        };

        return V065RenderFacts.SanitizeWithWarning(raw.TrimEnd());
    }

    private static string FormatCurrentLegacy(EmpireCompleteHumanView view,NativeEmpireQueryResponse resp)
    {
        if (!EmpirePreviewChecks.SafeResponse(view,view,resp.Selection,resp))
            return "The current collection could not be verified for your empire.";
        var p=resp.CurrentLegacyTooltip;
        var sb=new StringBuilder();
        sb.AppendLine($"## Empire screen · earned legacy traits · era {p.CurrentEraIndex} (turn {TurnVal(view)}, frame {FrameVal(resp)})");
        sb.AppendLine("Game tooltip text in the displayed order. Conditions describe the trait and may be inactive.");
        foreach (var row in p.Rows)
        {
            sb.AppendLine($"### {row.Title} (`{row.TraitName}`)");
            sb.AppendLine(row.Effects.Length==0 ? "(The game returned empty text.)" : row.Effects);
        }
        return sb.ToString();
    }

    private static string FormatSettlementOutputs(
        EmpireCompleteHumanView view, NativeEmpireQueryResponse resp, SettlementOutputsPreviewDto p)
    {
        var sb = new StringBuilder(512);
        sb.AppendLine($"## Settlement Outputs Preview: {CityLabel(view, p.SettlementGuid)} (Turn {TurnVal(view)}, Frame {FrameVal(resp)})");
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))
            sb.AppendLine($"- {TextVal(p.OriginWorkplace)} -> {TextVal(p.DestinationWorkplace)} | Requested population=`{p.MovedPopulationsCount}`. The game returned the assignment below.");
        else
            sb.AppendLine($"- **Transfer**: Origin=`{TextVal(p.OriginWorkplace)}` -> Destination=`{TextVal(p.DestinationWorkplace)}` | MovedPop=`{p.MovedPopulationsCount}`");
        sb.AppendLine($"- **Net Yields**: Growth=`{Signed(p.GrowthNetExact)}`, Production=`{Signed(p.ProductionNetExact)}`, Money=`{Signed(p.MoneyNetExact)}`, Science=`{Signed(p.ScienceNetExact)}`");
        sb.AppendLine($"- **Growth & Public Order (%)**: GrowthGain%=`{Signed(p.GrowthGainInPercentExact)}`, PublicOrderTarget%=`{Num(p.PublicOrderTargetInPercentExact)}`, PublicOrderGain%=`{Signed(p.PublicOrderGainInPercentExact)}`");
        sb.AppendLine($"- **Resulting Pop Assignment**: Food=`{IntVal(p.PopFood)}`, Industry=`{IntVal(p.PopIndustry)}`, Money=`{IntVal(p.PopMoney)}`, Science=`{IntVal(p.PopScience)}`");
        sb.AppendLine("Read-only native preview. No order sent.");
        return sb.ToString();
    }

    private static string FormatCityMergeAndLiberate(
        EmpireCompleteHumanView view, NativeEmpireQueryResponse resp, CityMergeAndLiberatePreviewDto p)
    {
        var sb = new StringBuilder(1024);
        string seatTag = view?.Meta != null ? $"E{view.Meta.EmpireIndex}" : "unknown";
        sb.AppendLine($"## City Merge & Liberate Preview: {seatTag} (Turn {TurnVal(view)}, Frame {FrameVal(resp)})");
        if (resp.Selection?.SettlementGuid is ulong scopeGuid)
            sb.AppendLine($"- **Scope**: {CityLabel(view, scopeGuid)}");

        var merges = p.MergeOptions ?? new List<CityMergeOptionPreviewDto>();
        sb.AppendLine($"### Merge Options ({merges.Count})");
        if (merges.Count == 0)
        {
            sb.AppendLine("- None");
        }
        else
        {
            foreach (var m in merges)
            {
                if (m == null) continue;
                sb.AppendLine(
                    $"- {CityLabel(view, m.IntoCityGuid)} <- {CityLabel(view, m.ToMergeCityGuid)}: " +
                    $"CanBeMerge=`{BoolVal(m.CanBeMerge)}`, Cost=`{Num(m.CostExact)}`, FailureFlags=`{TextVal(m.FailureFlags)}`");
            }
        }

        var libs = p.LiberateOptions ?? new List<CityLiberateOptionPreviewDto>();
        sb.AppendLine($"### Liberate & Detach-All Options ({libs.Count})");
        if (libs.Count == 0)
        {
            sb.AppendLine("- None");
        }
        else
        {
            foreach (var l in libs)
            {
                if (l == null) continue;
                sb.AppendLine(
                    $"- {CityLabel(view, l.CityGuid)}: " +
                    $"CanLiberate=`{BoolVal(l.CanLiberate)}`, CanDetachAllTerritories=`{BoolVal(l.CanDetachAllTerritories)}`");
            }
        }

        sb.AppendLine("Read-only native preview. No order sent.");
        return sb.ToString();
    }

    private static string FormatConstructiblePrereqs(
        EmpireCompleteHumanView view, NativeEmpireQueryResponse resp, ConstructiblePrereqsPreviewDto p)
    {
        var sb = new StringBuilder(1024);
        sb.AppendLine($"## Constructible Prerequisites: `{TextVal(p.DefinitionName)}` in {CityLabel(view, p.SettlementGuid)} (Turn {TurnVal(view)}, Frame {FrameVal(resp)})");
        sb.AppendLine($"- **MissingResourceMalusRatio**: `{Num(p.MissingResourceMalusRatioExact)}` | **AnyMissingDistricts**: `{BoolVal(p.AnyMissingDistricts)}`");

        var resources = p.Resources ?? new List<ConstructibleResourcePrereqDto>();
        sb.AppendLine($"### Resource Prerequisites ({resources.Count})");
        if (resources.Count == 0)
        {
            sb.AppendLine("- None");
        }
        else
        {
            foreach (var r in resources)
            {
                if (r == null) continue;
                string defPart = string.IsNullOrWhiteSpace(r.ResourceDefinitionName)
                    ? string.Empty
                    : $" (Def=`{CleanInline(r.ResourceDefinitionName)}`)";
                sb.AppendLine(
                    $"- `{TextVal(r.Resource)}`{defPart}: Minimal=`{Num(r.MinimalLevelAccessExact)}`, Optimal=`{Num(r.OptimalLevelAccessExact)}`"+
                    CatalogQuote.Supremacy(view,p.DefinitionName,r.Resource,r.ResourceDefinitionName));
            }
        }

        var districts = p.DistrictPrereqs ?? new List<ConstructibleDistrictPrereqDto>();
        sb.AppendLine($"### District Prerequisites ({districts.Count})");
        if (districts.Count == 0)
        {
            sb.AppendLine("- None");
        }
        else
        {
            foreach (var d in districts)
            {
                if (d == null) continue;
                sb.AppendLine(
                    $"- `{IntVal(d.CurrentDistrictCount)}/{IntVal(d.DesiredDistrictCount)}` | " +
                    $"IsValid=`{BoolVal(d.IsValid)}` | Descriptor=`{TextVal(d.DistrictDescriptorName)}` | Text={MarkupTextVal(d.Text)}");
            }
        }

        sb.AppendLine("Read-only native preview. No order sent.");
        return sb.ToString();
    }

    private static string FormatNationalProjectCost(
        EmpireCompleteHumanView view, NativeEmpireQueryResponse resp, NationalProjectCostPreviewDto p)
    {
        var sb = new StringBuilder(512);
        sb.AppendLine($"## National Project Cost Preview: `{TextVal(p.DefinitionName)}` (Turn {TurnVal(view)}, Frame {FrameVal(resp)})");
        sb.AppendLine($"- **DefinitionName**: `{TextVal(p.DefinitionName)}`");
        sb.AppendLine($"- **Settlement**: {(p.SettlementGuid.HasValue ? CityLabel(view, p.SettlementGuid.Value) : "none (empire-wide)")}");
        sb.AppendLine($"- **StartingProduction**: `{Num(p.StartingProductionExact)}`");
        sb.AppendLine($"- **LeftProductionCost**: `{Num(p.LeftProductionCostExact)}`");
        sb.AppendLine("Read-only native preview. No order sent.");
        return sb.ToString();
    }

    private static string FormatNarrativeEvent(
        EmpireCompleteHumanView view, NativeEmpireQueryResponse resp, NarrativeEventDetailsPreviewDto p)
    {
        if (NarrativeScope.Current(view?.Meta) && (!EmpirePreviewChecks.MatchesView(view,resp.Selection) ||
            resp.Selection.NarrativeEventGuid!=p.NarrativeEventGuid ||
            !NarrativeScope.DetailChoices(view,p,resp.Selection.ChoiceIndex)))
            return "Refresh your own pending event before inspecting details.";
        var sb = new StringBuilder(2048);
        var pending = view?.EventsAndNotifications?.PendingNarrativeEvents?
            .FirstOrDefault(e => e != null && e.EventGuid == p.NarrativeEventGuid);
        string titlePart = pending != null && !string.IsNullOrWhiteSpace(pending.DefinitionName)
            ? $" (`{CleanInline(pending.DefinitionName)}`)"
            : string.Empty;
        sb.AppendLine($"## Narrative Event Details: `eventGuid={p.NarrativeEventGuid}`{titlePart} (Turn {TurnVal(view)}, Frame {FrameVal(resp)})");

        var locParams = EmpirePreviewChecks.MatchesView(view,resp.Selection) && resp.Selection.NarrativeEventGuid==p.NarrativeEventGuid &&
            EmpirePreviewChecks.NarrativeParametersScoped(view,p)
            ? p.LocalizedParams : new List<NarrativeLocalizedParamDto>();
        sb.AppendLine($"### Localized Parameters ({locParams.Count})");
        if (locParams.Count==0)sb.AppendLine("- No verified parameters.");
        for (int i=0;i<locParams.Count;i++)
            sb.AppendLine($"- [{i}] String=`{ParamTextVal(locParams[i].StringValue)}`");

        var choices = p.Choices ?? new List<NarrativeChoiceDetailDto>();
        sb.AppendLine($"### Choices ({choices.Count})");
        if (choices.Count == 0)
        {
            sb.AppendLine("- None");
        }
        else
        {
            foreach (var ch in choices)
            {
                if (ch == null) continue;
                sb.AppendLine($"#### Choice #{ch.ChoiceIndex}");
                if (NarrativeScope.Current(view?.Meta))
                {
                    string lockReason = ch.FailureFlags == "Disable" && !string.IsNullOrWhiteSpace(ch.Failure)
                        ? $" | **LockReason**: {MarkupTextVal(ch.Failure)}"
                        : string.Empty;
                    sb.AppendLine($"- **FailureFlags** {TextVal(ch.FailureFlags)}{lockReason}");
                }
                else sb.AppendLine($"- **FailureFlags**: `{TextVal(ch.FailureFlags)}` | **Failure**: {MarkupTextVal(ch.Failure)}");

                var effects = ch.Effects ?? new List<NarrativeChoiceEffectDetailDto>();
                sb.AppendLine($"- **Effects ({effects.Count})**:");
                if (effects.Count == 0)
                {
                    sb.AppendLine("  - None");
                }
                else
                {
                    foreach (var eff in effects)
                    {
                        if (eff == null) continue;
                        sb.AppendLine($"  - {FormatNarrativeEffect(eff)}");
                    }
                }

                var shifts = ch.IdeologyShifts ?? new List<NarrativeIdeologyShiftDto>();
                if (shifts.Count==0 && NarrativeScope.Current(view?.Meta))
                {
                    sb.AppendLine("- No verified change to the ideology rulers.");
                    continue;
                }
                sb.AppendLine($"- **IdeologyShifts ({shifts.Count})**:");
                if (shifts.Count == 0)
                {
                    sb.AppendLine("  - None");
                }
                else
                {
                    foreach (var s in shifts)
                    {
                        if (s == null) continue;
                        sb.AppendLine(
                            $"  - `{TextVal(s.AxisName)}`: " +
                            $"Current(`{TextVal(s.CurrentOrientation)}`, Section=`{IntVal(s.CurrentSection)}`, Value=`{IntVal(s.CurrentValue)}`) -> " +
                            $"Preview(`{TextVal(s.PreviewOrientation)}`, Section=`{IntVal(s.PreviewSection)}`, Value=`{IntVal(s.PreviewValue)}`)");
                    }
                }

                AppendStringBullets(sb, "LostEffectLines", ch.LostEffectLines);
                AppendStringBullets(sb, "NewEffectLines", ch.NewEffectLines);
                AppendStringBullets(sb, "LostCostModifierLines", ch.LostCostModifierLines);
                AppendStringBullets(sb, "NewCostModifierLines", ch.NewCostModifierLines);
            }
        }

        sb.AppendLine("Read-only native preview. No order sent.");
        return sb.ToString();
    }

    private static string FormatNarrativeEffect(NarrativeChoiceEffectDetailDto eff)
    {
        var parts = new List<string>(10)
        {
            $"Type=`{TextVal(eff.EffectType)}`"
        };
        if (eff.StatusName != null) parts.Add($"Status=`{CleanInline(eff.StatusName)}`");
        if (eff.StatusDurationIsPermanent==true)parts.Add("Duration=permanent");
        else if (eff.StatusDuration.HasValue) parts.Add($"Duration=`{eff.StatusDuration.Value.ToString(CultureInfo.InvariantCulture)}`");
        if (eff.EntityType != null) parts.Add($"EntityType=`{CleanInline(eff.EntityType)}`");
        if (eff.EntityName != null) parts.Add($"Entity=`{CleanInline(eff.EntityName)}`");
        if (eff.Action != null) parts.Add($"Action=`{CleanInline(eff.Action)}`");
        if (eff.ExoticDiplomaticAbility != null) parts.Add($"ExoticAbility=`{CleanInline(eff.ExoticDiplomaticAbility)}`");
        if (eff.AxisName != null) parts.Add($"Axis=`{CleanInline(eff.AxisName)}`");
        if (eff.AxisDelta.HasValue || eff.AxisName != null) parts.Add($"AxisDelta=`{SignedInt(eff.AxisDelta)}`");
        if (eff.CivicName != null) parts.Add($"Civic=`{CleanInline(eff.CivicName)}`");
        if (eff.CivicChoiceName != null) parts.Add($"CivicChoice=`{CleanInline(eff.CivicChoiceName)}`");
        parts.Add($"Localization={MarkupTextVal(eff.Localization)}");
        return string.Join(" | ", parts);
    }

    private static string FormatCulturalOsmosis(
        EmpireCompleteHumanView view, NativeEmpireQueryResponse resp, CulturalOsmosisPreviewDto p)
    {
        var sb = new StringBuilder(1024);
        sb.AppendLine($"## Cultural Osmosis Preview: `{TextVal(p.EventType)}` — `{TextVal(p.ItemName)}` (Turn {TurnVal(view)}, Frame {FrameVal(resp)})");
        sb.AppendLine($"- **OsmosisEventId**: `{TextVal(p.OsmosisEventId)}` | **EventType**: `{TextVal(p.EventType)}` | **ItemName**: `{TextVal(p.ItemName)}`");
        sb.AppendLine("- **Order Routing**: `OrderPurchaseCulturalOsmosisEvent` applies strictly to `{3=TechnologyForSale, 5=CivicsShakedown}` (not `2=ScientificOsmosis`).");

        bool isTech = string.Equals(p.EventType, "TechnologyForSale", StringComparison.Ordinal);
        bool isCivic = string.Equals(p.EventType, "CivicsShakedown", StringComparison.Ordinal);

        if (isTech || !isCivic)
        {
            sb.AppendLine("### Technology Info");
            sb.AppendLine($"- **Technology**: `{TextVal(p.TechnologyName)}` | **State**: `{TextVal(p.TechnologyState)}` | **Era**: `{IntVal(p.TechnologyEraIndex)}`");
            sb.AppendLine($"- **Research**: Cost=`{Num(p.ResearchCostExact)}`, Invested%=`{Num(p.ResearchInvestedPercentExact)}`, RemainingTurns=`{IntVal(p.RemainingTurns)}`");
            var unlocks = p.TechUnlocks ?? new List<string>();
            sb.AppendLine($"- **Unlocks ({unlocks.Count})**: {(unlocks.Count == 0 ? "None" : string.Join(", ", unlocks.Select(u => $"`{TextVal(u)}`")))}");
            var prereqs = p.TechPrerequisites ?? new List<string>();
            sb.AppendLine($"- **Prerequisites ({prereqs.Count})**: {(prereqs.Count == 0 ? "None" : string.Join(", ", prereqs.Select(r => $"`{TextVal(r)}`")))}");
        }

        if (isCivic || !isTech)
        {
            sb.AppendLine("### Osmosis Civic Info");
            sb.AppendLine($"- **Civic**: `{TextVal(p.CivicName)}` | **ChoiceName**: `{TextVal(p.ChoiceName)}` | **CurrentChoiceIndex**: `{IntVal(p.CurrentChoiceIndex)}` | **ForcedChoiceIndex**: `{IntVal(p.ForcedChoiceIndex)}`");
            AppendStringBullets(sb, "ChoiceEffectLines", p.ChoiceEffectLines);
            AppendStringBullets(sb, "ChoiceCostModifierLines", p.ChoiceCostModifierLines);
            AppendStringBullets(sb, "DiscardEffectLines", p.DiscardEffectLines);
            AppendStringBullets(sb, "DiscardCostModifierLines", p.DiscardCostModifierLines);
            AppendObservedOsmosisCivicComparison(sb, view, p);
        }

        sb.AppendLine("Read-only native preview. No order sent.");
        return sb.ToString();
    }

    private static string FormatTerraformation(
        EmpireCompleteHumanView view, NativeEmpireQueryResponse resp, TerraformationPreviewDto p)
    {
        var sb = new StringBuilder(1024);
        sb.AppendLine($"## Terraformation Preview: `{TextVal(p.TerraformationName)}` in {CityLabel(view, p.SettlementGuid)} (Turn {TurnVal(view)}, Frame {FrameVal(resp)})");
        var tiles = p.ValidTiles ?? new List<TerraformationValidTileDto>();
        sb.AppendLine($"- **Settlement**: {CityLabel(view, p.SettlementGuid)} | **Terraformation**: `{TextVal(p.TerraformationName)}` | **Valid Explored Tiles**: `{tiles.Count}`");
        if (tiles.Count == 0)
        {
            sb.AppendLine("- None");
        }
        else
        {
            foreach (var tile in tiles)
            {
                if (tile == null) continue;
                sb.AppendLine($"- `({tile.Column},{tile.Row})` | TileIndex=`{tile.TileIndex}`");
            }
        }
        sb.AppendLine("Read-only native preview (restricted to tiles explored by you). No order sent.");
        return sb.ToString();
    }

    private static string FormatFaithAndReligion(
        EmpireCompleteHumanView view, NativeEmpireQueryResponse resp, FaithAndReligionPreviewDto p)
    {
        var sb = new StringBuilder(1024);
        string relLabel = ReligionLabel(view, p.ReligionIndex);
        sb.AppendLine($"## Faith & Religion Preview: {relLabel} (`religionId={p.ReligionIndex}`) (Turn {TurnVal(view)}, Frame {FrameVal(resp)})");
        string cityScope = p.SettlementGuid.HasValue ? CityLabel(view, p.SettlementGuid.Value) : "none";
        string terrScope = p.TerritoryIndex.HasValue ? TerritoryLabel(view, p.TerritoryIndex.Value) : "none";
        sb.AppendLine($"- **Scope**: Settlement={cityScope} | Territory={terrScope}");

        var faithLines = p.FaithLines ?? new List<NativeBreakdownLineDto>();
        sb.AppendLine($"### Faith Breakdown ({faithLines.Count})");
        if (!p.SettlementGuid.HasValue && !p.TerritoryIndex.HasValue && faithLines.Count == 0)
            sb.AppendLine("- Not requested (no settlement or territory scope specified).");
        else
            AppendBreakdownBullets(sb, faithLines);

        var followers = p.KnownEmpireFollowers ?? new List<ReligionEmpireFollowerDto>();
        sb.AppendLine($"### Known Empire Followers ({followers.Count})");
        if (followers.Count == 0)
        {
            sb.AppendLine("- None");
        }
        else
        {
            foreach (var row in followers)
            {
                if (row == null) continue;
                sb.AppendLine(
                    $"- `{EmpireTag(view, row.EmpireIndex)}`: IsStateReligion=`{BoolVal(row.IsStateReligion)}`, " +
                    $"HolySites=`{IntVal(row.HolySitesCount)}`, Followers=`{IntVal(row.FollowersCount)}`");
            }
        }

        sb.AppendLine("Read-only native preview (restricted to empires known to you). No order sent.");
        return sb.ToString();
    }

    private static string FormatSphereAndMinor(
        EmpireCompleteHumanView view, NativeEmpireQueryResponse resp, SphereAndMinorPreviewDto p)
    {
        var sb = new StringBuilder(1024);
        bool hasSphere = p.PartnerEmpireIndex.HasValue || p.OtherTerritoriesInMySphere.HasValue || p.MyTerritoriesInOtherSphere.HasValue;
        bool hasMinor = p.MinorEmpireIndex.HasValue ||
                        (p.PatronageNetLines != null && p.PatronageNetLines.Count > 0) ||
                        (p.KnownEmpirePatronageStocks != null && p.KnownEmpirePatronageStocks.Count > 0);
        string meTag = view?.Meta != null ? $"E{view.Meta.EmpireIndex}" : "unknown";

        string partnerTag = EmpireIdOrUnknown(p.PartnerEmpireIndex);
        if (hasSphere && hasMinor)
            sb.AppendLine($"## Sphere of Influence & Minor Relation Preview: {meTag} (Turn {TurnVal(view)}, Frame {FrameVal(resp)})");
        else if (hasSphere)
            sb.AppendLine($"## Sphere of Influence Preview: {meTag} <-> {partnerTag} (Turn {TurnVal(view)}, Frame {FrameVal(resp)})");
        else
            sb.AppendLine($"## Minor Faction Relation Preview: {MinorLabel(view, p.MinorEmpireIndex)} (Turn {TurnVal(view)}, Frame {FrameVal(resp)})");

        if (hasSphere)
        {
            sb.AppendLine($"### Cultural Sphere of Influence ({meTag} <-> {partnerTag})");
            sb.AppendLine("- *Note*: Base-game Cultural Sphere of Influence (independent of Diplomacy expansion/Consulates): counts partner territories culturally dominated by you (OtherInMySphere) and your territories culturally dominated by them (MyInOtherSphere).");
            string otherMatched = FormatMatchingSphereTerritories(view, p.OtherTerritoriesInMySphere, p.PartnerEmpireIndex, view?.Meta?.EmpireIndex);
            string myMatched = FormatMatchingSphereTerritories(view, p.MyTerritoriesInOtherSphere, view?.Meta?.EmpireIndex, p.PartnerEmpireIndex);
            sb.AppendLine($"- **OtherInMySphere**: `{IntVal(p.OtherTerritoriesInMySphere)}`{otherMatched}");
            sb.AppendLine($"- **MyInOtherSphere**: `{IntVal(p.MyTerritoriesInOtherSphere)}`{myMatched}");
        }

        if (hasMinor)
        {
            sb.AppendLine($"### Minor Faction Patronage: {MinorLabel(view, p.MinorEmpireIndex)}");
            var minorDto = p.MinorEmpireIndex.HasValue
                ? view?.Diplomacy?.KnownMinorFactions?.FirstOrDefault(m => m != null && m.MinorEmpireIndex == p.MinorEmpireIndex.Value)
                : null;
            if (EnginePanelInspector.IsCitylessRebelMinor(minorDto))
            {
                string pf = string.IsNullOrWhiteSpace(minorDto!.PatronizeFailures) ? "NoCity" : minorDto.PatronizeFailures.Trim();
                sb.AppendLine($"- **Cityless Rebel Band (`PatronizeFailures={pf}`)**: Cityless rebel/roaming bands have no patronage pool, patronage net income, or patronage tiers (combat-only).");
            }
            else
            {
                if (EnginePanelInspector.IsNoCityLegacyBlockedMinor(minorDto))
                {
                    string pf = string.IsNullOrWhiteSpace(minorDto!.PatronizeFailures) ? "NoCity" : minorDto.PatronizeFailures.Trim();
                    sb.AppendLine($"- **Current Actionability: NONE — NoCity (`PatronizeFailures={pf}`)**: New patronage/treaty orders unavailable. Surviving native patronage stock and active treaties reported below are retained verbatim.");
                }
                var netLines = p.PatronageNetLines ?? new List<NativeBreakdownLineDto>();
                sb.AppendLine($"#### Patronage Net Breakdown ({netLines.Count})");
                AppendBreakdownBullets(sb, netLines);

                var stocks = p.KnownEmpirePatronageStocks ?? new List<EmpirePatronageStockDto>();
                sb.AppendLine($"#### Known Empire Patronage Stocks ({stocks.Count})");
                if (stocks.Count == 0)
                {
                    sb.AppendLine("- None");
                }
                else
                {
                    foreach (var row in stocks)
                    {
                        if (row == null) continue;
                        sb.AppendLine($"- `{EmpireTag(view, row.EmpireIndex)}`: Stock=`{Num(row.PatronageStockExact)}`");
                    }
                }
            }
        }

        sb.AppendLine("Read-only native preview (restricted to empires known to you). No order sent.");
        return sb.ToString();
    }

    private static string FormatMatchingSphereTerritories(
        EmpireCompleteHumanView? view, int? sphereCount, int? ownerEmpireIndex, int? dominantCultureEmpireIndex)
    {
        if (sphereCount is not > 0 || ownerEmpireIndex is not int owner || owner < 0 ||
            dominantCultureEmpireIndex is not int dom || dom < 0 || owner == dom ||
            view?.Map?.ExploredTerritories is not { Count: > 0 } explored)
            return string.Empty;

        var matched = explored
            .Where(t => t != null && t.TerritoryIndex >= 0 && t.OwnerEmpireIndex == owner && t.DominantCultureEmpireIndex == dom)
            .OrderBy(t => t.TerritoryIndex)
            .Select(t => !string.IsNullOrWhiteSpace(t.Name)
                ? $"{MapIdentity.Name(t.Name, $"Terr#{t.TerritoryIndex}")} (Terr#{t.TerritoryIndex})"
                : $"Terr#{t.TerritoryIndex}")
            .ToList();
        return matched.Count > 0 ? $" — Explored matching territories: {string.Join(", ", matched)}" : string.Empty;
    }
}
