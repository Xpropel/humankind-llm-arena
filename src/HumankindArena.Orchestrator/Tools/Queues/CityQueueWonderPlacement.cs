using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class EditableQueueToolHandler
{
    internal static string FormatWonderPlacementCommandExample(string targetKey, string definitionName) =>
        $"city_queue(cityId=\"{targetKey}\", op=\"start_shared\", item=\"{definitionName}\", x=<x>, y=<y>)";

    internal static string FormatWonderFundCommand(string targetKey, string partName) =>
        string.IsNullOrWhiteSpace(partName) ? "Inspect the active project's ParticipationDefinitionName." :
        $"city_queue(cityId=\"{targetKey}\", op=\"shared\", item=\"{partName}\")";
    private static void CheckPlacementState(EmpireCompleteHumanView view, SettlementCompleteState city, ArtificialWonderDto wonder)
    {
        int viewer = view.Meta.EmpireIndex;
        if (!wonder.IsClaimedByViewer || wonder.ClaimerEmpireIndex != viewer ||
            wonder.ClaimedByEmpireIndex >= 0 && wonder.ClaimedByEmpireIndex != viewer ||
            wonder.IsBuilt || wonder.IsInConstruction || wonder.BuiltTileIndex >= 0 || wonder.CanPlaceNow!=true ||
            wonder.Status is "Built" or "Destroyed" or "Finished" or "InConstruction")
        {
            var reason = DiagnoseCityQueueWonderRequest(view,new(wonder,false),city,"start_shared",city.Name,
                city.SettlementGuid.ToString(CultureInfo.InvariantCulture),0);
            throw new QueueInputException(reason?.ErrorCode ?? "WonderPlacementNotAllowedNow",
                reason?.Message ?? $"Check the current claim, owner and site for {wonder.DefinitionName}.");
        }
    }

    private static void RequireOwnParticipation(EmpireCompleteHumanView view, SettlementCompleteState city,
        string name, AvailableConstructionDto? item)
    {
        var ewcList = view.WondersAndProjects?.EmpireWideConstructions;
        if (ewcList == null)
            throw new QueueInputException("SharedProjectUnavailable", "Active empire-wide projects are unavailable in this snapshot.");
        var projects = ewcList.Where(p => p != null && p.EmpireIndex == view.Meta.EmpireIndex &&
            p.IsAllocated && p.ParticipationDefinitionName == name && p.Status is "InConstruction" or "Freezed").Take(2).ToList();
        if (projects.Count != 1)
        {
            var inactive = projects.Count == 0
                ? ewcList.FirstOrDefault(p => p != null && p.EmpireIndex == view.Meta.EmpireIndex &&
                    p.IsAllocated && p.ParticipationDefinitionName == name &&
                    p.Status is "Built" or "Completed" or "Finished" or "Cancelled")
                : null;
            if (inactive != null)
                throw new QueueInputException("SharedProjectUnavailable",
                    $"Project {inactive.DefinitionName} is already {inactive.Status} — cannot join via {name}. A parent name cannot authorize participation.");
            throw new QueueInputException("SharedProjectUnavailable",
                "Choose one exact ParticipationDefinitionName from your own active empire-wide projects. A parent name cannot authorize participation.");
        }
        if (item?.IsSharedParticipation == false)
            throw new QueueInputException("SharedProjectUnavailable",
                $"{name} in city {city.SettlementGuid} is not a shared-project participation entry.");
        if (item is { IsAvailable: false })
        {
            string flags = !string.IsNullOrWhiteSpace(item.FullFailureFlags) &&
                           !item.FullFailureFlags.Equals("None", StringComparison.OrdinalIgnoreCase)
                ? item.FullFailureFlags.Trim()
                : (!string.IsNullOrWhiteSpace(item.FailureFlags) &&
                   !item.FailureFlags.Equals("None", StringComparison.OrdinalIgnoreCase)
                    ? item.FailureFlags.Trim()
                    : "unknown");
            throw new QueueInputException("SharedProjectUnavailable",
                $"Cannot join {name} in city {city.SettlementGuid} right now (FailureFlags={flags}).");
        }
        if (projects[0].ParticipatingSettlementGuids == null)
            throw new QueueInputException("SharedProjectUnavailable", "Participation for this project is unconfirmed.");
        if (projects[0].ParticipatingSettlementGuids.Contains(city.SettlementGuid) ||
            city.ConstructionQueue.Any(q => q.DefinitionName == name))
            throw new QueueInputException("AlreadyParticipating",
                $"City {city.SettlementGuid} already lists participation in {name}. Only an active queue head can contribute. Check {city.SettlementGuid}:queue.");
    }

    // Preview the exact city and tile. A failed read never authorizes a different site,
    // a claim, a participation order or a queue change.
    private static async Task CheckCityOrder(ToolSessionContext ctx, EmpireCompleteHumanView view,
        QueuePlan plan, GameActionCommandDto cmd, CancellationToken ct)
    {
        var cities = view.Settlements.Where(c => c.SettlementGuid == plan.City).Take(2).ToList();
        if (cities.Count != 1) throw new QueueInputException("InvalidCityId","The selected city is no longer in your current roster.");
        var city = cities[0];
        var p = cmd.Parameters;
        if (!p.TryGetValue("constructibleName",out var name)) return;
        if (cmd.ActionType == "leave_shared_project")
        {
            string? project = SharedProjectExit.Identity(SharedProjectExit.Find(view,plan.City,name,true));
            if (string.IsNullOrEmpty(project) || project != p.GetValueOrDefault(SharedProjectExit.Field))
                throw new QueueInputException("SharedProjectUnavailable","This city's project participation changed. Refresh the queue.");
            return;
        }
        var items = city.AvailableConstructions.Where(c => c.DefinitionName == name).Take(2).ToList();
        if (items.Count > 1) throw BadInput("The requested definition no longer identifies one row.");
        var item = items.SingleOrDefault();
        if (cmd.ActionType == "participate_shared_project")
        {
            RequireOwnParticipation(view,city,name,item);
            return;
        }
        if (cmd.ActionType == "enqueue_construction" &&
            (item?.IsAvailable != true || item.IsSharedParticipation == true || item.IsEmpireWideConstruction == true ||
             item.IsPositionable.HasValue && item.IsPositionable.Value != p.ContainsKey("tileIndex")))
            throw new QueueInputException("ConstructibleLocked",$"{name} is no longer available in this form. {item?.FullFailureFlags}");
        if (!p.TryGetValue("tileIndex",out var raw)) return;
        int tile = Number(raw,"tileIndex");
        int territory=CurrentOrderSite(view,city,cmd,name,tile);
        bool SameSite(DistrictPlacementOptionDto t) => t.TileIndex == tile && t.TerritoryIndex == territory &&
            t.Column == tile%view.Meta.WorldWidth && t.Row == tile/view.Meta.WorldWidth;

        if (cmd.ActionType == "start_empire_wide_construction")
        {
            if (PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) &&
                !PlayerViewBoundary.EmpirePlacementSelection(view,plan.City,name))
                throw new QueueInputException("ProjectSelectionUnavailable",ProjectSelectionMessage(view,plan.City,name));
            if (ctx.Bridge == null)
                throw new QueueInputException("WonderPlacementPreviewUnavailable","Live wonder/project placement preview requires an active bridge.");
            var preview = await ctx.Bridge.TryPreviewWonderPlacementAsync(ctx.EmpireIndex,
                new WonderPlacementPreviewRequestDto { DefinitionName = name, SettlementGuid = plan.City,
                    LoadId = view.Meta.LoadId, ExpectedTurn = view.Meta.Turn },ct);
            if (preview?.Succeeded != true || preview.ResultFrame is not int frame || frame < view.Meta.SandboxFrame ||
                preview.SettlementGuid != plan.City || preview.EmpireIndex != ctx.EmpireIndex ||
                preview.LoadId != view.Meta.LoadId || preview.Turn != view.Meta.Turn || preview.DefinitionName != name ||
                !PlayerViewBoundary.WonderSitesInScope(view,preview))
                throw new QueueInputException("WonderPlacementPreviewUnavailable","The current city placement check did not return a matching player frame.");
            if (preview.ValidTiles?.Count(SameSite) != 1)
                throw new QueueInputException("InvalidWonderPlacementSite",
                    FormatInvalidWonderPlacementMessage(tile, name, plan.City, preview));
            return;
        }
        if (item == null) throw BadInput("Missing construction row.");
        if (string.Equals(item.Category, "Terraformation", StringComparison.OrdinalIgnoreCase))
        {
            await VerifyTerraformationPlacementWithQueryAsync(
                ctx.EmpireIndex, view, name, tile, plan.City, ctx.Bridge.TryEmpirePreviewAsync, ct);
            return;
        }
        // A NationalProject can require the engine's exclusion-radius filter. A normal
        // district evaluation cannot widen that set. Every other district must have
        // its own successful preview. Do not revive stale sites on a failed read.
        var valid = item.ValidPlacementTiles;
        if (item.Category != "NationalProject")
        {
            string? failure=null;
            var live = await InspectionAndMetaToolHandler.ReadCityPreview(view,city,item,ctx.Bridge.TryPreviewDistrictPlacementAsync,ct,
                onFailure:reason=>failure=reason,allowUnlistedSnapshotOnly:true);
            if (live == null)
                throw new QueueInputException("PlacementUnverified","Live placement could not be confirmed for this city, load and queue."+
                    (failure==null?"":" District placement status="+failure+"."));
            if (live.SnapshotOnlyTiles?.Any(t=>t.TileIndex==tile)==true)
                throw new QueueInputException("PlacementUnverified",
                    $"Site {tile} for {name} appears only in this city's snapshot. Live placement unconfirmed. No order sent. " +
                    PlacementRefresh(plan.City, name));
            valid = live.Build.ValidPlacementTiles;
        }
        if (valid.Count(SameSite) != 1)
            throw new QueueInputException("PlacementUnverified",$"The engine did not confirm site {tile} for {name} in this city. " +
                DescribeInvalidPlacementHexReason(city,item,tile,plan.Operation) +
                (item.Category == "NationalProject" ? "" : " No order sent for this step. " + PlacementRefresh(plan.City, name)));
    }

    internal static string PlacementRefresh(ulong city, string definitionName) =>
        $"Refresh map_city(cityId=\"{city}\", previewItem=\"{definitionName}\", compact=true). Use only this item's confirmed sites.";

    internal static async Task VerifyTerraformationPlacementWithQueryAsync(
        int empireIndex,
        EmpireCompleteHumanView view,
        string name,
        int tile,
        ulong cityGuid,
        Func<NativeEmpireQueryRequest, EmpireCompleteHumanView, CancellationToken, Task<NativeEmpireQueryResponse?>> query,
        CancellationToken ct)
    {
        var req = new NativeEmpireQueryRequest
        {
            Kind = EmpirePreviewChecks.TerraformationKind,
            Viewer = empireIndex,
            Turn = view.Meta.Turn,
            GameId = view.Meta.GameId,
            LoadId = view.Meta.LoadId,
            SettlementGuid = cityGuid,
            DefinitionName = name
        };
        ct.ThrowIfCancellationRequested();
        var resp = await query(req, view, ct);
        ct.ThrowIfCancellationRequested();
        if (resp?.Succeeded != true ||
            (resp.SandboxFrame is int rf && rf < view.Meta.SandboxFrame) ||
            resp.Terraformation is not { } terra ||
            terra.SettlementGuid != cityGuid ||
            !string.Equals(terra.TerraformationName, name, StringComparison.Ordinal) ||
            terra.ValidTiles == null)
        {
            string status = resp?.RequestStatus ?? "Unavailable";
            throw new QueueInputException("PlacementUnverified",
                $"Terraformation placement could not be confirmed for {name} in city {cityGuid} (status={status}). " +
                $"Query view_panel(tab=\"cities\", targetId=\"{cityGuid}:terraformation:{name}\").");
        }
        int w = view.Meta.WorldWidth;
        if (w <= 0 || terra.ValidTiles.Count(t => t != null && t.TileIndex == tile && t.Column == tile % w && t.Row == tile / w) != 1)
        {
            throw new QueueInputException("PlacementUnverified",
                $"Site {tile} was not confirmed by RequestTerraformationPlacementEvaluation for {name} in city {cityGuid} " +
                $"(ValidTileCount={terra.ValidTiles.Count}). Query view_panel(tab=\"cities\", targetId=\"{cityGuid}:terraformation:{name}\").");
        }
    }

    internal static string FormatInvalidWonderPlacementMessage(
        int tile, string name, ulong cityGuid, WonderPlacementPreviewDto preview)
    {
        int? validCount = preview.ValidTileCount ?? preview.ValidTiles?.Count;
        string validCountText = validCount.HasValue ? validCount.Value.ToString(CultureInfo.InvariantCulture) : "unknown";
        string exclusion = preview.ExclusionRadius.HasValue ? $", ExclusionRadius={preview.ExclusionRadius.Value.ToString(CultureInfo.InvariantCulture)}" : string.Empty;
        var samples = (preview.ValidTiles ?? new List<DistrictPlacementOptionDto>())
            .Where(t => t != null).OrderBy(t => t.TileIndex).Take(5)
            .Select(t => $"({t.Column.ToString(CultureInfo.InvariantCulture)},{t.Row.ToString(CultureInfo.InvariantCulture)})").ToList();
        string sampleText = samples.Count > 0 ? $" SampleLegalTiles=[{string.Join(", ", samples)}]." : " SampleLegalTiles=[].";
        string sightHint = NationalProjectDiagnostics.FormatPreviewExclusionRadiusNote(preview.ExclusionRadius, validCount);
        return $"Site {tile} was not confirmed for {name} in city {cityGuid} (ValidTileCount={validCountText}{exclusion}).{sampleText}{sightHint} Check the live map.";
    }
}
