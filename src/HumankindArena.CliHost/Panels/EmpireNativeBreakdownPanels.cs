using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

/// <summary>
/// R50/R52: Authoritative routing, validation, and discovery-pointer catalog for all player-safe
/// economy, city, society, diplomacy, religion, pollution, terraformation, and property breakdown
/// native <c>Request*</c> types. Keeps pure helpers in one focused module without inventing defaults
/// or weakening seat, ownership, or FoW guards.
/// </summary>
public static class EmpireNativeBreakdownPanels
{
    public sealed record NativeRequestRouteEntry(
        string NativeRequestType,
        string BridgeSurface,
        string RouteKind,
        string PanelTab,
        string SelectorTemplate,
        string ScopeRule);

    /// <summary>
    /// IL-verified <c>Amplitude.Mercury.Simulation.BreakdownOptions</c> enum values
    /// (from <c>property_breakdown.il.txt</c>):
    /// None=0, IgnoreGainSignBeforeMerging=1, IgnoreCategoryForSorting=2,
    /// TranslateValueAsPercent=4, TranslateValueWithDecimals=8, HideCategories=16.
    /// Empire property breakdowns pass TranslateValueWithDecimals (8).
    /// Settlement property breakdowns (including PublicOrderTarget in SandboxTooltipEvaluators)
    /// pass None (0) pending native UI caller IL proof; District entities are not admitted by
    /// PlayerPropertyCatalog and use RequestDistrictPropertiesEvaluation (&lt;cityId&gt;:district_props:&lt;districtGuid&gt;).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, int> VerifiedBreakdownOptions =
        new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["None"] = 0,
            ["IgnoreGainSignBeforeMerging"] = 1,
            ["IgnoreCategoryForSorting"] = 2,
            ["TranslateValueAsPercent"] = 4,
            ["TranslateValueWithDecimals"] = 8,
            ["HideCategories"] = 16
        };

    /// <summary>
    /// Complete audited inventory of all 31 R52 economy/city/society/diplomacy/religion/pollution/
    /// terraformation native <c>Request*</c> types plus <c>RequestPropertyBreakdownEvaluation</c> (R50).
    /// </summary>
    public static readonly IReadOnlyList<NativeRequestRouteEntry> AuditedNativeRequests = new[]
    {
        new NativeRequestRouteEntry(
            "RequestConstructibleDistrictPrerequisites", "empire-preview",
            EmpirePreviewChecks.ConstructiblePrereqsKind, "cities",
            "<cityId>:prereqs:<Def>", "Own settlement and visible constructible card"),
        new NativeRequestRouteEntry(
            "RequestConstructibleResourcePrerequisites", "empire-preview",
            EmpirePreviewChecks.ConstructiblePrereqsKind, "cities",
            "<cityId>:prereqs:<Def>", "Own settlement and supremacy-scoped constructible card"),
        new NativeRequestRouteEntry(
            "RequestConstructibleUnlockFailureFlags", "extra-preview",
            NativeExtrasChecks.ConstructibleUnlockKind, "cities|research|wonders",
            "unlock_fail:<Def>[:<cityId>]", "Own optional settlement; hidden wonders rejected"),
        new NativeRequestRouteEntry(
            "RequestCulturalOsmosisSaleItem", "empire-preview",
            EmpirePreviewChecks.CulturalOsmosisKind, "events",
            "osmosis:<eventId>", "Active {3=TechnologyForSale, 5=CivicsShakedown} offer for viewer (not 2=ScientificOsmosis)"),
        new NativeRequestRouteEntry(
            "RequestDiplomaticAbilityEffectEvaluation", "extra-preview",
            NativeExtrasChecks.DiplomaticAbilityKind, "diplomacy",
            "ability_fx:<category>:<level|abilityName>", "Static descriptor from viewer agreement catalog"),
        new NativeRequestRouteEntry(
            "RequestDiplomaticMoraleDetails", "diplomacy-details",
            WarDiplomacyDetailChecks.MoraleKind, "diplomacy",
            "<partner>:morale", "Confirmed full diplomatic contact with living major empire"),
        new NativeRequestRouteEntry(
            "RequestDistrictPlacementEvaluation", "district-placement-preview",
            "district_placement", "cities|map_city",
            "<cityId>:placements | map_city(cityId, previewItem)", "Own settlement; explored valid tiles"),
        new NativeRequestRouteEntry(
            "RequestDistrictPlacementFailures", "empire-preview",
            EmpirePreviewChecks.DistrictFailuresKind, "cities",
            "<cityId>:district_xy:<Def>:x,y | <cityId>:district_fail:<Def>:<tileIndex>[,...]",
            "Own settlement; explored tiles within jurisdiction and FoW-gated flags"),
        new NativeRequestRouteEntry(
            "RequestDistrictPropertiesEvaluation", "empire-preview",
            EmpirePreviewChecks.DistrictPropertiesKind, "cities",
            "<cityId>:district_props:<districtGuid>", "Own district in own built_districts list"),
        new NativeRequestRouteEntry(
            "RequestEmpireWideConstructionPlacement", "wonder-placement-preview",
            "wonder_placement", "wonders|map_city",
            "map_city(cityId, previewItem=\"<WonderOrProjectDef>\")",
            "Own settlement; ExclusionRadius FoW-gated"),
        new NativeRequestRouteEntry(
            "RequestFaithBreakdown", "empire-preview",
            EmpirePreviewChecks.FaithReligionKind, "religion",
            "details:<religionId>:city:<cityId> | details:<religionId>:territory:<terrIdx>",
            "Known religion; own settlement or own territory"),
        new NativeRequestRouteEntry(
            "RequestInfluenceBreakdown", "snapshot-baked",
            "snapshot_influence_breakdown", "economy|cities",
            "view_panel(tab=\"economy\") | view_panel(tab=\"cities\", targetId=\"<cityId>:overview\")",
            "Own settlement and viewer economy snapshot"),
        new NativeRequestRouteEntry(
            "RequestLiberateCityFailures", "empire-preview",
            EmpirePreviewChecks.CityMergeLiberateKind, "cities",
            "merge_liberate | <cityId>:merge_liberate", "Own settlements only"),
        new NativeRequestRouteEntry(
            "RequestMergeCityCosts", "empire-preview",
            EmpirePreviewChecks.CityMergeLiberateKind, "cities",
            "merge_liberate | <cityId>:merge_liberate", "Own cities only"),
        new NativeRequestRouteEntry(
            "RequestMinorFactionOrientationTendency", "empire-preview",
            EmpirePreviewChecks.MinorTendencyKind, "diplomacy|minors",
            "minor:<minorId>:tendency:<axis>", "Known minor faction; influencing empires FoW-filtered"),
        new NativeRequestRouteEntry(
            "RequestMinorFactionRelationEvaluation", "empire-preview",
            EmpirePreviewChecks.SphereMinorKind, "diplomacy|minors",
            "minor:<minorId>:relation", "Known minor faction; patronage stocks filtered to known majors"),
        new NativeRequestRouteEntry(
            "RequestMinorTreatyEffectEvaluation", "empire-preview",
            EmpirePreviewChecks.MinorTreatyEffectsKind, "diplomacy|minors",
            "minor:<minorId>:treaty:<name>", "Known minor faction; validated viewer MinorTreatyNames"),
        new NativeRequestRouteEntry(
            "RequestNarrativeEventChoiceIdeologyEffects", "empire-preview",
            EmpirePreviewChecks.NarrativeEventKind, "events",
            "narrative:<eventGuid>[:<choiceIdx>]", "Pending narrative event owned by viewer"),
        new NativeRequestRouteEntry(
            "RequestNarrativeEventDetails", "empire-preview",
            EmpirePreviewChecks.NarrativeEventKind, "events",
            "narrative:<eventGuid>[:<choiceIdx>]", "Pending narrative event; localized args scoped to viewer"),
        new NativeRequestRouteEntry(
            "RequestNationalProjectCostReduction", "empire-preview",
            EmpirePreviewChecks.NationalProjectCostKind, "wonders|projects",
            "project_cost:<Def>:<cityId>", "Own settlement with matching national project card"),
        new NativeRequestRouteEntry(
            "RequestPollutionTerritoryBreakdown", "snapshot-baked",
            "snapshot_pollution_breakdown", "cities|economy|rules",
            "view_panel(tab=\"cities\", targetId=\"<cityId>:overview\") | economy:climate | rules:pollution",
            "Own attached territories only"),
        new NativeRequestRouteEntry(
            "RequestPropertyBreakdownEvaluation", "empire-preview",
            EmpirePreviewChecks.PropertyBreakdownKind, "empire|economy|resources|cities",
            "property_breakdown:<entityGuid>:<Prop>[:<Sub>] | prop:<Prop> | <cityId>:prop:<Prop>[:<Sub>]",
            "Own empire or own settlement; PlayerPropertyCatalog fail-closed"),
        new NativeRequestRouteEntry(
            "RequestReligionDetails", "empire-preview",
            EmpirePreviewChecks.FaithReligionKind, "religion",
            "details:<religionId>[:city:<cityId>|:territory:<terrIdx>]",
            "Known religion; follower rows filtered to known majors"),
        new NativeRequestRouteEntry(
            "RequestResourceAccessBreakdown", "snapshot-baked",
            "snapshot_resource_receipt", "economy|resources|trade",
            "resource:<ResourceId> | resource:<MapId>",
            "Viewer own discovered & appeared resources; foreign offers filtered to known partners"),
        new NativeRequestRouteEntry(
            "RequestResourceDepositExtractionBreakdown", "empire-preview",
            EmpirePreviewChecks.DepositExtractionKind, "economy|resources",
            "deposit:<tileIdx>", "Explored revealed deposit owned by viewer or live-visible"),
        new NativeRequestRouteEntry(
            "RequestSettlementImprovementGainsEvaluation", "snapshot-baked",
            "snapshot_and_inspect_definition", "cities|inspect_definition",
            "<cityId>:infra | inspect_definition(definitionType=\"constructible\", definitionName=\"<Def>\", contextCityId=\"<cityId>\")",
            "Own settlement context only"),
        new NativeRequestRouteEntry(
            "RequestSettlementOutputsPreview", "empire-preview",
            EmpirePreviewChecks.SettlementOutputsKind, "cities",
            "<cityId>:outputs:<sourceWorkplace>:<destinationWorkplace>:<count>",
            "Own settlement and valid distinct workplace names"),
        new NativeRequestRouteEntry(
            "RequestSimulationEventEffectsMultipleEvaluations", "empire-preview",
            EmpirePreviewChecks.CurrentLegacyKind, "cultures",
            "legacy_current", "Viewer current-era legacy trait collection"),
        new NativeRequestRouteEntry(
            "RequestSphereOfInfluenceWithOtherEmpire", "empire-preview",
            EmpirePreviewChecks.SphereMinorKind, "diplomacy|minors",
            "<partner>:sphere", "Confirmed full diplomatic contact with living major empire"),
        new NativeRequestRouteEntry(
            "RequestStatusInfosEffectsEvaluation", "empire-preview",
            EmpirePreviewChecks.StatusEffectsKind, "empire|cities|military",
            "status_fx:<entityGuid>", "Own entity (empire, settlement, army, squadron, or unit)"),
        new NativeRequestRouteEntry(
            "RequestTerraformationPlacementEvaluation", "empire-preview",
            EmpirePreviewChecks.TerraformationKind, "cities",
            "<cityId>:terraformation:<Def>", "Own settlement; returned tiles explored-only"),
        new NativeRequestRouteEntry(
            "RequestTradeRoadCount", "empire-preview",
            EmpirePreviewChecks.TradeRoadsKind, "economy|resources|trade",
            "trade_node:<terrIdx>", "Explored owned or live-visible node; IsStolen withheld; unappeared resources dropped")
    };

    /// <summary>
    /// MR03: Catalog of the 7 newly wired safe unconstructed native <c>Request*</c> types
    /// (kept separate from <see cref="AuditedNativeRequests"/> so R52's 32-entry invariant holds).
    /// </summary>
    public static readonly IReadOnlyList<NativeRequestRouteEntry> Mr03SafeNativeRequests = new[]
    {
        new NativeRequestRouteEntry(
            "RequestConstructibleEffectEvaluation", "extra-preview",
            NativeExtrasChecks.ConstructibleEffectsKind, "cities|inspect_definition",
            "extra-preview kind=constructible_effects", "Own optional settlement context; hidden wonders rejected"),
        new NativeRequestRouteEntry(
            "RequestStatusInfosEffectsPreview", "extra-preview",
            NativeExtrasChecks.StatusPreviewKind, "inspect_definition",
            "extra-preview kind=status_preview", "Static status definition lookup; duration 0..1000"),
        new NativeRequestRouteEntry(
            "RequestUnlockEmpireBonusEffectEvaluation", "extra-preview",
            NativeExtrasChecks.UnlockEmpireBonusKind, "cultures|inspect_definition",
            "extra-preview kind=unlock_empire_bonus", "Static descriptor lookup in DescriptorEvaluation/Descriptor DB"),
        new NativeRequestRouteEntry(
            "RequestSimulationEventEffectsEvaluation", "extra-preview",
            NativeExtrasChecks.SimEventEffectsKind, "events|inspect_definition",
            "extra-preview kind=sim_event_effects", "Server-loaded effects only; narrative_event must belong to viewer"),
        new NativeRequestRouteEntry(
            "RequestAllTechnologies", "GET /api/v1/empires/{id}/tech-tree|extra-preview",
            NativeExtrasChecks.AllTechnologiesKind, "research",
            "GET /api/v1/empires/{id}/tech-tree | extra-preview kind=all_technologies",
            "EmpireIndex strictly forced to viewer seat; unmet contributors masked via ResearchVisibility"),
        new NativeRequestRouteEntry(
            "RequestDiplomaticAbility", "extra-preview",
            NativeExtrasChecks.DiplomaticAbilityGateKind, "diplomacy",
            "extra-preview kind=diplomatic_ability_gate",
            "MajorEmpire viewer forced; rejects Unset, non-MajorEmpire, WithEmpireIndex<0 on 3/5/6, fogged TargetGUID"),
        new NativeRequestRouteEntry(
            "RequestNarrativeEventLocalizedStringParameters", "extra-preview",
            NativeExtrasChecks.NarrativeEventParamsKind, "events",
            "extra-preview kind=narrative_event_params",
            "Pending narrative event owned by viewer; args matched against snapshot LocalizationArgs")
    };

    public static string FormatMr03ExtraPreviewHint() =>
        "MR03 native extras (live bridge): extra-preview kinds=[constructible_effects, status_preview, unlock_empire_bonus, sim_event_effects, all_technologies, diplomatic_ability_gate, narrative_event_params] | tech-tree: GET /api/v1/empires/{id}/tech-tree | live rules: view_panel(tab=\"rules\", targetId=\"live\").";

    public static bool IsReservedPropertyBreakdownSelector(string? raw) =>
        !string.IsNullOrWhiteSpace(raw) &&
        raw.Trim().StartsWith("property_breakdown:", StringComparison.OrdinalIgnoreCase);

    public static bool IsPropertyBreakdownTabAllowed(string? tab)
    {
        if (string.IsNullOrWhiteSpace(tab)) return false;
        return tab.Trim().ToLowerInvariant() is "empire" or "economy" or "resources" or "cities" or "settlements";
    }

    public static bool TryParsePropertyBreakdownSelector(
        string? raw,
        out ulong entityGuid,
        out string propertyName,
        out string? subPropertyName)
    {
        entityGuid = 0UL;
        propertyName = string.Empty;
        subPropertyName = null;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        string trimmed = raw.Trim();
        string[] parts = trimmed.Split(':', StringSplitOptions.None);
        if (parts.Length is not (3 or 4))
            return false;
        if (!parts[0].Equals("property_breakdown", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!ulong.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out entityGuid) || entityGuid == 0UL)
            return false;
        if (!PlayerPropertyCatalog.Identifier(parts[2]))
            return false;
        if (parts.Length == 4)
        {
            if (!PlayerPropertyCatalog.Identifier(parts[3]))
                return false;
            subPropertyName = parts[3];
        }
        propertyName = parts[2];
        return true;
    }

    /// <summary>
    /// Parses <c>property_breakdown:&lt;entityGuid&gt;:&lt;propertyName&gt;[:&lt;subPropertyName&gt;]</c>
    /// into a <see cref="NativeEmpireQueryRequest"/> without substituting or inventing an entity GUID.
    /// Ownership and property membership remain strictly enforced by <see cref="EmpirePreviewChecks.CanQuery"/>
    /// and the Bridge's <see cref="PlayerPropertyCatalog"/> checks.
    /// </summary>
    public static NativeEmpireQueryRequest? BuildPropertyBreakdownRequest(string? tab, string? raw)
    {
        if (!IsPropertyBreakdownTabAllowed(tab))
            return null;
        if (!TryParsePropertyBreakdownSelector(raw, out ulong entityGuid, out string propName, out string? subPropName))
            return null;
        return new NativeEmpireQueryRequest
        {
            Kind = EmpirePreviewChecks.PropertyBreakdownKind,
            EntityGuid = entityGuid,
            PropertyName = propName,
            SubPropertyName = subPropName
        };
    }

    private static string OwnEmpireGuidOrPlaceholder(EmpireCompleteHumanView? view) =>
        view?.Meta != null && view.Meta.EmpireGuid > 0UL
            ? view.Meta.EmpireGuid.ToString(CultureInfo.InvariantCulture)
            : "<empireGuid>";

    private static string OwnCityGuidOrPlaceholder(EmpireCompleteHumanView? view, SettlementCompleteState? city)
    {
        if (city != null && city.SettlementGuid > 0UL && EmpirePreviewChecks.OwnsSettlement(view, city.SettlementGuid))
            return city.SettlementGuid.ToString(CultureInfo.InvariantCulture);
        return "<cityId>";
    }

    public static string FormatEmpireNativePreviewPointer(EmpireCompleteHumanView? view)
    {
        string empId = OwnEmpireGuidOrPlaceholder(view);
        return $"- *Native Previews*: `view_panel(tab=\"empire\", targetId=\"property_breakdown:{empId}:<Prop>\" | \"prop:list\" | \"prop:<Prop>\" | \"status_fx:<entityGuid>\")` (live bridge).";
    }

    public static string FormatEconomyNativePreviewPointer(EmpireCompleteHumanView? view, bool pollutionDisabled = false)
    {
        string empId = OwnEmpireGuidOrPlaceholder(view);
        string pollSuffix = pollutionDisabled
            ? string.Empty
            : "; per-city pollution: `view_panel(tab=\"cities\", targetId=\"<cityId>:overview\")` & `rules:pollution`";
        return $"- *Native Previews*: `view_panel(tab=\"economy\", targetId=\"property_breakdown:{empId}:<Prop>\" | \"prop:list\" | \"prop:StrategicAccess\" | \"prop:LuxuryAccess\" | \"prop:<Prop>\" | \"deposit:<tileIdx>\" | \"trade_node:<terrIdx>\" | \"resource:<ResourceId>\")`{pollSuffix}.";
    }

    public static string FormatCitiesNativePreviewPointer(EmpireCompleteHumanView? view, SettlementCompleteState? singleCity = null)
    {
        string cityId = OwnCityGuidOrPlaceholder(view, singleCity);
        string empId = OwnEmpireGuidOrPlaceholder(view);
        return $"- *Native Previews*: `view_panel(tab=\"cities\", targetId=\"{cityId}:built_districts\" | \"{cityId}:outputs:<sourceWorkplace>:<destinationWorkplace>:<count>\" | \"merge_liberate\" | \"{cityId}:merge_liberate\" | \"{cityId}:prereqs:<Def>\" | \"unlock_fail:<Def>[:{cityId}]\" | \"{cityId}:district_xy:<Def>:x,y\" (one coordinate) | \"{cityId}:district_fail:<Def>:<tileIndex>[,<tileIndex>...]\" | \"{cityId}:district_props:<districtGuid>\" | \"{cityId}:fortification:<districtGuid>\" | \"{cityId}:terraformation:<Def>\" | \"{cityId}:prop:list\" | \"{cityId}:prop:<Prop>\" | \"property_breakdown:{cityId}:<Prop>\" | \"property_breakdown:{empId}:<Prop>\" | \"status_fx:<guid>\")`.";
    }

    public static string FormatSettlementIndexNativePreviewPointer(EmpireCompleteHumanView? view)
    {
        string empId = OwnEmpireGuidOrPlaceholder(view);
        return $"- *Native Previews*: `view_panel(tab=\"cities\", targetId=\"merge_liberate\" | \"<cityId>:outputs:<src>:<dst>:<n>\" | \"<cityId>:prereqs:<Def>\" | \"<cityId>:terraformation:<Def>\" | \"unlock_fail:<Def>[:<cityId>]\" | \"<cityId>:prop:list\" | \"property_breakdown:<cityId>:<Prop>\" | \"property_breakdown:{empId}:<Prop>\")` (live bridge).";
    }

    public static string FormatEventsNativePreviewPointer(EmpireCompleteHumanView? view)
    {
        string narrativeExample = "narrative:<eventGuid>[:<choiceIdx>]";
        if (view?.EventsAndNotifications?.PendingNarrativeEvents is { Count: > 0 } stories)
        {
            var firstStory = stories.FirstOrDefault(e => e != null && EmpirePreviewChecks.OwnsNarrativeEvent(view, e.EventGuid));
            if (firstStory != null)
                narrativeExample = $"narrative:{firstStory.EventGuid.ToString(CultureInfo.InvariantCulture)}[:<choiceIdx>]";
        }
        string osmosisExample = "osmosis:<eventId>";
        if (view?.CultureAndCivics?.ActiveOsmosisEvents is { Count: > 0 } offers)
        {
            var firstOffer = offers.FirstOrDefault(o => o != null && EmpirePreviewChecks.OwnsSaleOsmosisEvent(view, o.PlayerEventId));
            if (firstOffer != null && !string.IsNullOrWhiteSpace(firstOffer.PlayerEventId))
                osmosisExample = firstOffer.PlayerEventId.StartsWith("osmosis:", StringComparison.OrdinalIgnoreCase)
                    ? firstOffer.PlayerEventId
                    : $"osmosis:{firstOffer.PlayerEventId}";
        }
        return $"- *Native Previews*: `view_panel(tab=\"events\", targetId=\"{narrativeExample}\" | \"{osmosisExample}\")` (live bridge; pending own events only).";
    }

    public static string FormatWondersNativePreviewPointer(EmpireCompleteHumanView? view) =>
        "- *Native Previews*: `view_panel(tab=\"wonders\", targetId=\"project_cost:<Def>[:<cityId>]\" | \"unlock_fail:<Def>[:<cityId>]\")` | sites via `map_city(cityId, previewItem=\"<WonderOrProjectDef>\")` (live bridge).";

    public static string FormatReligionNativePreviewPointer(EmpireCompleteHumanView? view) =>
        "- *Native Previews*: `view_panel(tab=\"religion\", targetId=\"details:<religionId>\" | \"details:<religionId>:city:<cityId>\" | \"details:<religionId>:territory:<terrIdx>\")` (live bridge; own settlement/territory for faith breakdown).";

    public static string FormatRulesPollutionCrossLinks(EmpireCompleteHumanView? view) =>
        "- Live Pollution Views: `view_panel(tab=\"economy\", targetId=\"climate\")` (global atmosphere ladder) & `view_panel(tab=\"cities\", targetId=\"<cityId>:overview\")` (per-territory native pollution breakdown).";

    public static string FormatTradeNativePreviewPointer(EmpireCompleteHumanView? view) =>
        "- *Native Previews*: `view_panel(tab=\"trade\", targetId=\"trade_node:<terrIdx>\")` | `view_panel(tab=\"economy\", targetId=\"deposit:<tileIdx>\" | \"resource:<ResourceId>\")` (live bridge for trade_node/deposit).";

    public static string FormatResearchUnlockFailHint() =>
        "Unlock flags (live bridge): view_panel(tab=\"research\", targetId=\"unlock_fail:<Def>[:<cityId>]\") | full tree: GET /api/v1/empires/{id}/tech-tree.";
}
