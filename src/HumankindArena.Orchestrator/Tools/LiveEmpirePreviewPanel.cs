using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

internal static partial class LiveEmpirePreviewPanel
{
    private static bool TryParsePositiveGuid(string raw, out ulong guid) =>
        ulong.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out guid) && guid > 0UL;

    private static bool TryParseNonNegativeInt(string raw, out int value) =>
        int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= 0;

    private static bool IsCleanIdentifier(string raw) =>
        !string.IsNullOrWhiteSpace(raw) && !raw.Any(char.IsWhiteSpace);

    private static bool TryNormalizeWorkplace(string raw, out string canonical)
    {
        if (string.Equals(raw, "Food", StringComparison.OrdinalIgnoreCase)) { canonical = "Food"; return true; }
        if (string.Equals(raw, "Industry", StringComparison.OrdinalIgnoreCase)) { canonical = "Industry"; return true; }
        if (string.Equals(raw, "Money", StringComparison.OrdinalIgnoreCase)) { canonical = "Money"; return true; }
        if (string.Equals(raw, "Science", StringComparison.OrdinalIgnoreCase)) { canonical = "Science"; return true; }
        canonical = string.Empty;
        return false;
    }

    internal static bool TryParseSelector(string? tab, string? targetId, out NativeEmpireQueryRequest? template)
    {
        template = null;
        if (string.IsNullOrWhiteSpace(tab) || string.IsNullOrWhiteSpace(targetId))
            return false;

        string normTab = tab.Trim().ToLowerInvariant();
        string raw = targetId.Trim();

        switch (normTab)
        {
            case "cities":
            case "settlements":
                return TryParseCitiesSelector(raw, out template) ||
                       TryParseExtendedCitiesSelector(raw, out template);

            case "cultures" when raw.Equals("legacy_current",StringComparison.OrdinalIgnoreCase):
                template=new NativeEmpireQueryRequest {Kind=EmpirePreviewChecks.CurrentLegacyKind};
                return true;

            case "wonders":
            case "projects":
                return TryParseProjectsSelector(raw, out template);

            case "events":
                return TryParseEventsSelector(raw, out template);

            case "religion":
                return TryParseReligionSelector(raw, out template);

            case "diplomacy":
            case "minors":
                return TryParseDiplomacyOrMinorsSelector(raw, out template) ||
                       TryParseExtendedDiplomacyOrMinorsSelector(raw, out template);

            default:
                return TryParseExtendedTabSelector(normTab, raw, out template);
        }
    }

    private static bool TryParseCitiesSelector(string raw, out NativeEmpireQueryRequest? template)
    {
        template = null;
        if (raw.Equals("merge_liberate", StringComparison.OrdinalIgnoreCase))
        {
            template = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.CityMergeLiberateKind
            };
            return true;
        }

        string[] parts = raw.Split(':', StringSplitOptions.TrimEntries);

        if (parts.Length == 2 &&
            parts[1].Equals("merge_liberate", StringComparison.OrdinalIgnoreCase) &&
            TryParsePositiveGuid(parts[0], out ulong mergeScopeCity))
        {
            template = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.CityMergeLiberateKind,
                SettlementGuid = mergeScopeCity
            };
            return true;
        }

        if (parts.Length == 5 &&
            parts[1].Equals("outputs", StringComparison.OrdinalIgnoreCase) &&
            TryParsePositiveGuid(parts[0], out ulong outCity) &&
            TryNormalizeWorkplace(parts[2], out string origin) &&
            TryNormalizeWorkplace(parts[3], out string dest) &&
            TryParseNonNegativeInt(parts[4], out int count))
        {
            template = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.SettlementOutputsKind,
                SettlementGuid = outCity,
                OriginWorkplace = origin,
                DestinationWorkplace = dest,
                MovedPopulationsCount = count
            };
            return true;
        }

        if (parts.Length == 3 &&
            parts[1].Equals("prereqs", StringComparison.OrdinalIgnoreCase) &&
            TryParsePositiveGuid(parts[0], out ulong prereqCity) &&
            IsCleanIdentifier(parts[2]))
        {
            template = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.ConstructiblePrereqsKind,
                SettlementGuid = prereqCity,
                DefinitionName = parts[2]
            };
            return true;
        }

        if (parts.Length == 3 &&
            parts[1].Equals("terraformation", StringComparison.OrdinalIgnoreCase) &&
            TryParsePositiveGuid(parts[0], out ulong terraCity) &&
            IsCleanIdentifier(parts[2]))
        {
            template = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.TerraformationKind,
                SettlementGuid = terraCity,
                DefinitionName = parts[2]
            };
            return true;
        }

        if (parts.Length == 3 &&
            parts[1].Equals("district_props", StringComparison.OrdinalIgnoreCase) &&
            TryParsePositiveGuid(parts[0], out ulong propsCity) &&
            TryParsePositiveGuid(parts[2], out ulong propsDistrict))
        {
            template = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.DistrictPropertiesKind,
                SettlementGuid = propsCity,
                DistrictGuid = propsDistrict
            };
            return true;
        }

        return false;
    }

    private static bool TryParseProjectsSelector(string raw, out NativeEmpireQueryRequest? template)
    {
        template = null;
        string[] parts = raw.Split(':', StringSplitOptions.TrimEntries);
        if ((parts.Length is 2 or 3) &&
            parts[0].Equals("project_cost", StringComparison.OrdinalIgnoreCase) &&
            IsCleanIdentifier(parts[1]))
        {
            ulong? cityGuid = null;
            if (parts.Length == 3)
            {
                if (!TryParsePositiveGuid(parts[2], out ulong parsedCity))
                    return false;
                cityGuid = parsedCity;
            }
            template = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.NationalProjectCostKind,
                DefinitionName = parts[1],
                SettlementGuid = cityGuid
            };
            return true;
        }
        return false;
    }

    private static bool TryParseEventsSelector(string raw, out NativeEmpireQueryRequest? template)
    {
        template = null;
        if (raw.StartsWith("osmosis:", StringComparison.OrdinalIgnoreCase))
        {
            string tail = raw["osmosis:".Length..].Trim();
            if (!IsCleanIdentifier(tail))
                return false;

            string canonical;
            if (tail.StartsWith("osmosis:", StringComparison.OrdinalIgnoreCase))
            {
                string inner = tail["osmosis:".Length..].Trim();
                if (!IsCleanIdentifier(inner) || inner.Contains(':'))
                    return false;
                canonical = "osmosis:" + inner;
            }
            else
            {
                if (tail.Contains(':'))
                    return false;
                canonical = "osmosis:" + tail;
            }

            template = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.CulturalOsmosisKind,
                OsmosisEventId = canonical
            };
            return true;
        }

        string[] parts = raw.Split(':', StringSplitOptions.TrimEntries);
        if ((parts.Length is 2 or 3) &&
            parts[0].Equals("narrative", StringComparison.OrdinalIgnoreCase) &&
            TryParsePositiveGuid(parts[1], out ulong eventGuid))
        {
            int? choiceIdx = null;
            if (parts.Length == 3)
            {
                if (!TryParseNonNegativeInt(parts[2], out int parsedChoice))
                    return false;
                choiceIdx = parsedChoice;
            }
            template = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.NarrativeEventKind,
                NarrativeEventGuid = eventGuid,
                ChoiceIndex = choiceIdx
            };
            return true;
        }

        return false;
    }

    private static bool TryParseReligionSelector(string raw, out NativeEmpireQueryRequest? template)
    {
        template = null;
        string[] parts = raw.Split(':', StringSplitOptions.TrimEntries);
        if (parts.Length < 2 ||
            !parts[0].Equals("details", StringComparison.OrdinalIgnoreCase) ||
            !TryParseNonNegativeInt(parts[1], out int religionIndex))
        {
            return false;
        }

        if (parts.Length == 2)
        {
            template = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.FaithReligionKind,
                ReligionIndex = religionIndex
            };
            return true;
        }

        if (parts.Length == 4)
        {
            if (parts[2].Equals("city", StringComparison.OrdinalIgnoreCase) &&
                TryParsePositiveGuid(parts[3], out ulong cityGuid))
            {
                template = new NativeEmpireQueryRequest
                {
                    Kind = EmpirePreviewChecks.FaithReligionKind,
                    ReligionIndex = religionIndex,
                    SettlementGuid = cityGuid
                };
                return true;
            }

            if (parts[2].Equals("territory", StringComparison.OrdinalIgnoreCase) &&
                TryParseNonNegativeInt(parts[3], out int territoryIndex))
            {
                template = new NativeEmpireQueryRequest
                {
                    Kind = EmpirePreviewChecks.FaithReligionKind,
                    ReligionIndex = religionIndex,
                    TerritoryIndex = territoryIndex
                };
                return true;
            }
        }

        return false;
    }

    private static bool TryParseDiplomacyOrMinorsSelector(string raw, out NativeEmpireQueryRequest? template)
    {
        template = null;
        string[] parts = raw.Split(':', StringSplitOptions.TrimEntries);

        if (parts.Length == 2 && parts[1].Equals("sphere", StringComparison.OrdinalIgnoreCase))
        {
            string left = parts[0];
            if (left.StartsWith("E", StringComparison.OrdinalIgnoreCase))
                left = left[1..];
            if (!TryParseNonNegativeInt(left, out int partnerId))
                return false;
            template = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.SphereMinorKind,
                PartnerEmpireIndex = partnerId
            };
            return true;
        }

        if (parts.Length == 3 &&
            parts[0].Equals("minor", StringComparison.OrdinalIgnoreCase) &&
            parts[2].Equals("relation", StringComparison.OrdinalIgnoreCase) &&
            TryParseNonNegativeInt(parts[1], out int minorId))
        {
            template = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.SphereMinorKind,
                MinorEmpireIndex = minorId
            };
            return true;
        }

        return false;
    }

    internal static async Task<ToolProcessOutcome> ReadAsync(
        EmpireCompleteHumanView view,
        int seat,
        int turn,
        string tab,
        string selector,
        string? page,
        Func<NativeEmpireQueryRequest, EmpireCompleteHumanView, CancellationToken, Task<NativeEmpireQueryResponse?>>? query,
        CancellationToken ct)
    {
        string key = string.IsNullOrWhiteSpace(tab) ? "empire" : tab.Trim().ToLowerInvariant();
        ToolProcessOutcome Reject(string code, string message) =>
            new(false, $"ERROR [{code}]: {message}", new(), view!, code, key);

        if (view?.Meta == null || seat < 0 || view.Meta.EmpireIndex != seat || view.Meta.Turn != turn ||
            string.IsNullOrEmpty(view.Meta.GameId) || string.IsNullOrEmpty(view.Meta.LoadId))
        {
            return Reject("EmpirePreviewUnavailable", "Current player observation does not match this seat, turn, or session. Refresh your panel.");
        }

        bool city=IsCityRequest(tab,selector);
        if ((!TryParseSelector(tab,selector,out var req) && !(city && CityCoordinate(view,selector,out req))) || req==null)
            return Reject("InvalidEmpirePreviewSelector",city ? CitySyntax(view,selector) :
                "Unrecognized native preview selector for this tab.");
        req.Viewer = seat;
        req.Turn = turn;
        req.GameId = view.Meta.GameId;
        req.LoadId = view.Meta.LoadId;

        BindExtendedContextFromView(view, req);

        if (req.Kind == EmpirePreviewChecks.PropertyBreakdownKind && PlayerPropertyCatalog.Current(view))
        {
            var local=ReadPlayerProperty(view,req,key,page);
            if (local!=null)return local;
        }

        // If a view holds a non-prefixed synthetic osmosis ID while the caller passed `osmosis:<id>`,
        // accept the exact unprefixed match only when the canonical `osmosis:<id>` form did not match.
        if (req.Kind == EmpirePreviewChecks.CulturalOsmosisKind &&
            !EmpirePreviewChecks.OwnsSaleOsmosisEvent(view, req.OsmosisEventId))
        {
            string trimmed = selector.Trim();
            if (trimmed.StartsWith("osmosis:", StringComparison.OrdinalIgnoreCase))
            {
                string rawTail = trimmed["osmosis:".Length..].Trim();
                if (!rawTail.StartsWith("osmosis:", StringComparison.OrdinalIgnoreCase) &&
                    EmpirePreviewChecks.OwnsSaleOsmosisEvent(view, rawTail))
                {
                    req.OsmosisEventId = rawTail;
                }
            }
        }

        ct.ThrowIfCancellationRequested();
        if (req.Kind == EmpirePreviewChecks.NationalProjectCostKind &&
            !EmpirePreviewChecks.CanQuery(view, req))
        {
            // Wonder and shared-project cards already carry the viewer's native
            // quotation. They are not NationalProjectCostReduction requests.
            string? observed=PlayerProjectCostPanel.Read(view,req.DefinitionName,req.SettlementGuid);
            if (observed==null) return Reject("EmpirePreviewOutOfScope", ProjectCostDirections(req.DefinitionName));
            if (!PanelPages.ReadSelection(observed,page,out var selected,false))
                return new(false,selected,new(),view,"InvalidPage",key);
            return new(true,selected,new(),view,TargetKey:key);
        }

        if (!EmpirePreviewChecks.CanQuery(view, req))
        {
            if (req.Kind==EmpirePreviewChecks.DistrictFailuresKind && HolySiteHint(view,selector) is string projectHint)
                return Reject("EmpirePreviewOutOfScope",projectHint);
            if (TryBuildOwnBattleUnitOutOfScopeHint(view, seat, req.Kind, req.UnitGuid) is string buHint)
                return Reject("EmpirePreviewOutOfScope", buHint);
            return Reject("EmpirePreviewOutOfScope", req.Kind is EmpirePreviewChecks.DistrictFailuresKind or
                EmpirePreviewChecks.SettlementOutputsKind ? CitySyntax(view, selector) : ExplainOutOfScope(req.Kind));
        }

        if (query == null)
        {
            if (req.Kind == EmpirePreviewChecks.UnitVeterancyKind &&
                TryReadOfflineUnitVeterancy(view, req, key, page) is ToolProcessOutcome offlineVet)
                return offlineVet;
            if (req.Kind == EmpirePreviewChecks.CityMergeLiberateKind)
                return Reject("EmpirePreviewUnavailable",
                    "Live bridge connection is required to inspect this preview. This live game preview requires an active connected game session; no offline preview data is fabricated. Check view_panel(tab=\"cities\") or read_manual(topic=\"02_settlements_districts_and_economy\") for recorded merge/liberate status and rules.");
            return Reject("EmpirePreviewUnavailable",
                "Live bridge connection is required to inspect this preview. This live game preview requires an active connected game session; no offline preview data is fabricated.");
        }

        ct.ThrowIfCancellationRequested();
        var station=StationedCity(view,key,req);
        var resp = await query(req, view, ct);
        ct.ThrowIfCancellationRequested();

        if (resp == null)
            return Reject("EmpirePreviewUnavailable", "Could not confirm live preview from the current game state. Refresh and try again.");

        if (!resp.Succeeded)
        {
            if (string.Equals(resp.RequestStatus, "DefinitionNotFound", StringComparison.Ordinal))
            {
                string missingDef = req.DefinitionName ?? req.AxisName ?? req.MinorTreatyName ?? "unknown";
                return Reject("DefinitionNotFound",
                    $"Definition `{missingDef}` was not found for `{req.Kind}` preview.");
            }
            if (string.Equals(resp.RequestStatus, EmpirePreviewChecks.UnknownPropertyNameStatus, StringComparison.Ordinal))
            {
                if (req.Kind == EmpirePreviewChecks.PropertyBreakdownKind &&
                    EmpirePreviewChecks.SafeResponse(view, view, req, resp))
                {
                    string diag = NativeEmpirePreviewPanels.Format(view, resp);
                    // Keep the failure and the complete catalog. Do not convert a modifier into a count.
                    if(station!=null && resp.SandboxFrame==station.Frame && station==StationedCity(view,key,req))
                    {
                        string id=station.City.ToString(CultureInfo.InvariantCulture);
                        diag+=$"\nNo stationed-unit count is published here. {id}:overview may show stability per unit.";
                        if(station.Target && resp.PropertyBreakdown?.AvailablePropertyNames?.Contains("PublicOrderTarget")==true)
                            diag+=$" {id}:prop:PublicOrderTarget shows target stability modifiers.";
                        diag+=" Rates, militia and unit positions cannot establish a headcount.";
                    }
                    if (!PanelPages.ReadSelection(diag,page,out var help,key is "cities" or "settlements"))
                        return new(false,help,new(),view,"InvalidPage",key);
                    return new(false, help, new(), view, EmpirePreviewChecks.UnknownPropertyNameStatus, key);
                }
                return Reject("EmpirePreviewUnavailable",
                    "Live preview response failed binding, freshness, or visibility verification. Refresh and try again.");
            }
            return Reject("EmpirePreviewUnavailable",
                $"Live `{req.Kind}` preview did not complete (status={SafeStatus(resp.RequestStatus)}). Refresh and try again.");
        }

        if (!EmpirePreviewChecks.SafeResponse(view, view, req, resp))
            return Reject("EmpirePreviewUnavailable", "Live preview response failed binding, freshness, or visibility verification. Refresh and try again.");

        string formatted = NativeEmpirePreviewPanels.Format(view, resp);
        bool validPage=PanelPages.ReadSelection(formatted,page,out var paged,key is "cities" or "settlements");
        if (!validPage)
            return new(false, paged, new(), view, "InvalidPage", key);

        return new(true, paged, new(), view, TargetKey: key);
    }

    private sealed record StationScope(string Game,string Load,int Seat,ulong Empire,int Turn,int Frame,
        long Observation,long? Sequence,DateTimeOffset At,ulong City,string Property,bool Target);

    private static StationScope? StationedCity(EmpireCompleteHumanView view,string tab,NativeEmpireQueryRequest q)
    {
        if(q.Kind!=EmpirePreviewChecks.PropertyBreakdownKind || q.SubPropertyName!=null ||
            q.PropertyName is not ("StationedUnitsCount" or nameof(SettlementLiveMeasuresDto.StabilityPerStationedUnit)) ||
            tab is not ("cities" or "settlements") || q.EntityGuid is not ulong id || id==0 ||
            view.Meta is not {IsAlive:true,WorldSeed:null,Turn:>0,SandboxFrame:>=0,EmpireGuid:>0,SeatObservationSequence:>0} m ||
            m.EmpireIndex<0 || m.EmpireIndex>=m.NumberOfMajorEmpires || id==m.EmpireGuid ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            m.CapturedAtUtc==default || !PlayerPropertyCatalog.Current(view) || view.UnavailableSections is not {Count:0} ||
            view.Settlements?.Where(c=>c?.SettlementGuid==id).Take(2).ToArray() is not [{Status:"City"}])return null;
        return new(m.GameId,m.LoadId,m.EmpireIndex,m.EmpireGuid,m.Turn,m.SandboxFrame,
            m.SeatObservationSequence.Value,m.ObservationSequence,m.CapturedAtUtc,id,q.PropertyName,
            PlayerPropertyCatalog.Read(view,id).Contains("PublicOrderTarget",null));
    }

    private static string SafeStatus(string? status) => status switch
    {
        "Timeout" or "DispatchUnavailable" or "Stale" or "OutOfScope" or "InvalidRequest" or "DefinitionNotFound" or EmpirePreviewChecks.UnknownPropertyNameStatus or "Unavailable" => status,
        _ => "Unavailable"
    };

    private static string ExplainOutOfScope(string kind) => kind switch
    {
        EmpirePreviewChecks.SettlementOutputsKind =>
            "Selected settlement is not owned by your seat or workplace transfer parameters are invalid.",
        EmpirePreviewChecks.CityMergeLiberateKind =>
            "Selected settlement is not owned by your seat.",
        EmpirePreviewChecks.ConstructiblePrereqsKind =>
            "Use an exact ID on your city's card, queue, visible technology or culture panel. A luxury manufactory also needs its own city requirement or the public supremacy tooltip.",
        EmpirePreviewChecks.NationalProjectCostKind =>
            "Use project_cost:<definition> for a visible wonder or own shared work. Costs are empire-wide. Append :<cityId> for city context, a holy site quote or a national project with a matching city card.",
        EmpirePreviewChecks.NarrativeEventKind =>
            "Selected narrative event is not a pending event for your seat.",
        EmpirePreviewChecks.CulturalOsmosisKind =>
            "Open `view_panel(tab=\"events\")` without targetId. Use the full `osmosis:` eventId of a listed TechnologyForSale or CivicsShakedown offer as targetId. A cityId or placeholder is invalid.",
        EmpirePreviewChecks.TerraformationKind =>
            "Selected settlement is not owned by your seat or terraformation definition is missing.",
        EmpirePreviewChecks.FaithReligionKind =>
            "Selected religion is unknown, or the optional settlement/territory is outside your seat's ownership or exploration.",
        EmpirePreviewChecks.SphereMinorKind =>
            "Selected major empire or minor faction is not currently known to your seat. A battle participant alone does not establish contact. Use view_panel(tab=\"minors\") for known minor IDs or view_panel(tab=\"military\",targetId=\"battle:<battleId>\") for a battle.",
        EmpirePreviewChecks.CurrentLegacyKind =>
            "No verified current-era collection is listed. Inspect one inherited trait with effects:<memberId> on your cultures panel.",
        EmpirePreviewChecks.DistrictPropertiesKind =>
            "Select a district listed for this city in your own built_districts panel.",
        _ => ExplainExtendedOutOfScope(kind)
    };
}
