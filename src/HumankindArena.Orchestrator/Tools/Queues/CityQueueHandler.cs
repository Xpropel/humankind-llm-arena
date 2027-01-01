using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class EditableQueueToolHandler
{
    private static void PlanCityAdd(QueuePlan plan, string callId, Dictionary<string,string> args,
        EmpireCompleteHumanView view, SettlementCompleteState city)
    {
        var requested = CityItems(args, plan.Operation);
        var tiles = new HashSet<int>();
        var unique = new HashSet<string>(StringComparer.Ordinal);
        for (int i=0;i<requested.Count;i++)
        {
            var entry=requested[i];
            try
            {
                if (entry.X.HasValue != entry.Y.HasValue)
                    throw BadInput("A site requires both x and y.");
                if (entry.X.HasValue && !tiles.Add(TileIndex(view,entry)))
                    throw new QueueInputException("DuplicateQueuedHexInBatch",
                        "Choose distinct sites. The city can have at most 1 queued construction per hex at a time.");
            }
            catch (QueueInputException ex) { Identify(ex,i);throw; }
        }
        for (int i=0;i<requested.Count;i++)
        {
            try { Plan(i); }
            catch (QueueInputException ex) { Identify(ex,i);throw; }
        }
        void Identify(QueueInputException ex,int i)
        {
            var entry=requested[i];
            string site=entry.X is int x && entry.Y is int y ? $" ({x},{y})" : "";
            string label=city.AvailableConstructions.Any(a=>a.DefinitionName==entry.ItemName) &&
                !ex.Message.Contains(entry.ItemName,StringComparison.Ordinal) ? $" {entry.ItemName}" : "";
            ex.Selection=$"cityId={plan.City} {plan.Operation} request {i+1}/{requested.Count}{site}{label}. ";
            // Identify runs during planning. The executor handles later rejects
            // against each dispatched command and does not use this selection text.
            ex.Selection+=requested.Count==1 ? "No order sent for this request. " :
                $"No orders sent from this batch (0/{requested.Count}). Earlier requests are unchanged. ";
            if(ex.Code=="UnknownConstructible")
                ex.Selection+=$"Check this city's own menu via view_panel(tab=\"cities\", targetId=\"{plan.City}:catalog\"). ";
        }
        void Plan(int i)
        {
            var entry = requested[i];
            string name = entry.ItemName;
            var matches = city.AvailableConstructions.Where(c => c.DefinitionName == name).Take(2).ToList();
            if (matches.Count > 1) throw BadInput($"Multiple catalog rows match {name}. An unambiguous definition is required.");
            var item = matches.SingleOrDefault();
            var wonders = view.WondersAndProjects.ArtificialWonders.Where(w => w.DefinitionName == name).Take(2).ToList();
            if (wonders.Count > 1) throw BadInput($"Ambiguous wonder {name}.");
            var wonder = wonders.SingleOrDefault();
            bool parent = wonder != null || item?.IsEmpireWideConstruction == true;
            bool participation = item?.IsSharedParticipation == true || item?.Category == "EmpireWideConstructionParticipation" ||
                view.WondersAndProjects.EmpireWideConstructions.Any(p => p.EmpireIndex == view.Meta.EmpireIndex &&
                    p.ParticipationDefinitionName == name);
            if (plan.Operation == "shared")
            {
                RequireOwnParticipation(view, city, name, item);
                AddCommand(plan,callId,"participate_shared_project",("constructibleName",name));
                return;
            }
            if (participation)
                throw BadInput($"Use city_queue(cityId=\"{plan.City}\", op=\"shared\", item=\"{name}\") to participate explicitly.");
            if (plan.Operation == "start_shared")
            {
                if (!parent) throw BadInput("Use the exact parent DefinitionName of a visible empire-wide project or claimed wonder.");
                if (wonder != null) CheckPlacementState(view,city,wonder);
                else if (item?.IsAvailable != true) throw new QueueInputException("ConstructibleLocked",
                    FormatConstructibleUnavailable($"Cannot start {name}.", item?.FailureFlags, item?.FullFailureFlags));
                int site = RequireSite(view, city, entry);
                AddCommand(plan, callId, "start_empire_wide_construction", ("constructibleName",name),
                    ("tileIndex",site.ToString(CultureInfo.InvariantCulture)));
                return;
            }
            if (parent)
                throw BadInput($"Use {FormatWonderPlacementCommandExample(plan.City.ToString(CultureInfo.InvariantCulture),name)} to start a site explicitly. Ordinary add/top cannot place this empire project. Recheck the city and site in map_city first.");
            if (item == null)
            {
                var reason = DiagnoseMissingCityConstructible(city,view,name,plan.Operation,i,entry.X,entry.Y);
                throw new QueueInputException(reason.ErrorCode,reason.Message);
            }
            if (item.Unicity is "OnePerSettlement" or "OnePerEmpire" or "OnePerWorld")
            {
                var queued = city.ConstructionQueue.FirstOrDefault(x => x.DefinitionName == name);
                if (queued != null || !unique.Add(name))
                    throw new QueueInputException("DuplicateQueuedProject", queued != null
                        ? $"{name} is already queued at index `[{queued.QueueIndex}]`. Use move to change its position."
                        : $"Submit at most **1 queued instance** of {name} in the same city.");
            }
            if (!item.IsAvailable)
            {
                string built=city.BuiltInfrastructuresObserved==true &&
                    city.BuiltInfrastructures?.Any(b=>b.DefinitionName==name)==true ? " Listed as built here." : "";
                throw new QueueInputException("ConstructibleLocked",
                    FormatConstructibleUnavailable($"{name} is unavailable.{built}", item.FailureFlags, item.FullFailureFlags))
                { MenuRecheck=InfrastructureBattleRecheck(view,city,requested,i,item)+MissileSiloRecheck(view,city,requested,item) };
            }
            var pop = ConstructionDuration.ObservedAmount(item.PopulationInstantExact, item.PopulationInstantCost);
            var residents = CityReadings.Population(city);
            if (pop > 0 && pop > residents)
                throw new QueueInputException("InsufficientPopulation", $"{name} requires {pop:0.###} Population. The city has {residents:0.###}.");
            var money = ConstructionDuration.ObservedAmount(item.MoneyInstantExact, item.MoneyInstantCost);
            if (money > 0 && money > BalanceReading.Money(view.Economy))
                throw new QueueInputException("InsufficientMoney", $"{name} requires {money:0.###} Money at the start.");
            var influence = ConstructionDuration.ObservedAmount(item.InfluenceInstantExact, item.InfluenceInstantCost);
            if (influence > 0 && influence > BalanceReading.Influence(view.Economy))
                throw new QueueInputException("InsufficientInfluence", $"{name} requires {influence:0.###} Influence at the start.");
            if (item.IsPositionable == null && PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion))
                throw new QueueInputException("PlacementUnverified",$"The catalog did not report whether {name} requires a site. Refresh the city menu.");
            if (item.Category == "ConstructibleAction" && LiveMapDatabase.NoDistrictMetadata(view, item))
            {
                if (name == "ConstructibleAction_RazeDistrict" && plan.Operation is "add" or "top" &&
                    requested.Count == 1 && entry.X.HasValue && entry.Y.HasValue)
                {
                    int razeTile = TileIndex(view, entry);
                    var razeQuery = CityActionSitesGuard.Select(view, city, item);
                    bool razeLiveVisible = view.Map?.ExploredHexTiles?.Any(h => h != null && h.TileIndex == razeTile && h.VisibilityState == "LiveVisible") == true;
                    if (razeQuery != null && razeLiveVisible &&
                        !city.ConstructionQueue.Any(q => q != null && q.TargetTileIndex == razeTile) &&
                        CityActionSitesGuard.SelectableCell(razeQuery, view, razeTile))
                    {
                        var razeCmd = AddCommand(plan, callId, "enqueue_construction", ("constructibleName", name),
                            ("atTop", plan.Operation == "top" ? "true" : "false"));
                        razeCmd.Parameters.Add("tileIndex", razeTile.ToString(CultureInfo.InvariantCulture));
                        return;
                    }
                }
                throw new QueueInputException("ActionSiteEvaluationRequired",
                    $"{name} is a positionable city action whose placement contract uses CityActionSites rather than district queueing. Inspect valid sites via map_city(cityId=\"{plan.City}\", previewItem=\"{name}\"). For ConstructibleAction_RazeDistrict, submit city_queue(op=\"add\"|\"top\", cityId=\"{plan.City}\", item=\"ConstructibleAction_RazeDistrict\", x, y) as a single order on a LiveVisible owned district tile confirmed by CityActionSites; other ConstructibleAction entries remain preview-only, and city_admin(op=\"remove_improvement\") accepts built Infrastructures only.");
            }
            bool positionable = item.IsPositionable ?? (item.ValidPlacementTiles.Count != 0 || item.Category is "Extension" or "ExtensionDistrict");
            if (!positionable && entry.X.HasValue)
                throw BadInput($"{name} does not accept a site. Omit x and y.");
            var cmd = AddCommand(plan, callId, "enqueue_construction", ("constructibleName",name),
                ("atTop", plan.Operation == "top" ? "true" : "false"));
            if (positionable) cmd.Parameters.Add("tileIndex", RequireSite(view,city,entry,
                item.IsPositionable==true && item.Category is ("Extension" or "ExtensionDistrict"),requested).ToString(CultureInfo.InvariantCulture));
        }
    }

    // Read only the input city's menu. Planning stopped at the selected row.
    // A common flag on other entries is a menu observation, not a second validation.
    private static string InfrastructureBattleRecheck(EmpireCompleteHumanView view, SettlementCompleteState city,
        List<RequestedBuildItem> requested, int index, AvailableConstructionDto selected)
    {
        static bool BattleLocked(AvailableConstructionDto row) =>
            row is {Category:"SettlementImprovement", IsAvailable:false, IsPositionable:false, ProviderEmpireIndex:-1,
                IsEmpireWideConstruction:not true, IsSharedParticipation:false, IsArtificialWonder:not true,
                FailureFlags:"ConstructionInsideBattle", FullFailureFlags:"ConstructionInsideBattle"} &&
            row.DefinitionName?.StartsWith("Infrastructure_",StringComparison.Ordinal)==true;
        if (!BattleLocked(selected) || requested[index].X!=null || requested[index].Y!=null ||
            city.Status!="City" || !city.IsAbleToProduce || view.UnavailableSections is not {Count:0} ||
            view.Meta is not {WorldSeed:null, IsAlive:true, EmpireGuid:>0, SandboxFrame:>0, SeatObservationSequence:>0} ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20)) return "";

        var menu=city.AvailableConstructions.ToLookup(r=>r.DefinitionName,StringComparer.OrdinalIgnoreCase);
        bool SameLock(RequestedBuildItem request)
        {
            var rows=menu[request.ItemName];
            if (request.X!=null || request.Y!=null || rows.Count()!=1) return false;
            var row=rows.First();
            return row.DefinitionName==request.ItemName && BattleLocked(row);
        }
        if (!SameLock(requested[index])) return "";
        bool all=index==0 && requested.Count>1 &&
            requested.Select(r=>r.ItemName).Distinct(StringComparer.OrdinalIgnoreCase).Count()==requested.Count &&
            requested.All(SameLock);
        string scope=all ? $"all {requested.Count} requested items" : "this entry";
        return $". At F{view.Meta.SandboxFrame} the menu shows a battle lock on {scope} despite IsAbleToProduce=true. "+
            $"Recheck view_panel(tab=\"cities\",targetId=\"{city.SettlementGuid}:infra:compact\"). Skip locked rows.";
    }

    private static string MissileSiloRecheck(EmpireCompleteHumanView view, SettlementCompleteState city,
        List<RequestedBuildItem> requested, AvailableConstructionDto selected)
    {
        if (!FormatConstructibleFailureFlags(selected.FailureFlags, selected.FullFailureFlags)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(f => f.Equals("NoMissileSpawnPointAvailable", StringComparison.OrdinalIgnoreCase))) return "";
        bool batchOrQueued = requested.Any(r => r.ItemName.Equals("Extension_Base_MissileSilo", StringComparison.OrdinalIgnoreCase)) ||
            city.ConstructionQueue?.Any(q => q != null && q.DefinitionName.Equals("Extension_Base_MissileSilo", StringComparison.OrdinalIgnoreCase)) == true;
        var silos = view.Settlements.Where(s => s != null && s.Status == "City" &&
            s.Districts?.Any(d => d != null && d.DefinitionName == "Extension_Base_MissileSilo" &&
                !string.Equals(d.Status, "Destroyed", StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrWhiteSpace(d.InactiveFlags) || string.Equals(d.InactiveFlags, "None", StringComparison.OrdinalIgnoreCase))) == true)
            .OrderBy(s => s.SettlementGuid).ToArray();
        if (!batchOrQueued && silos.Length == 0) return "";
        var notes = new List<string>(2);
        if (batchOrQueued) notes.Add("Queuing Extension_Base_MissileSilo in the same batch or city queue does not satisfy NoMissileSpawnPointAvailable until silo construction completes (finish or buyout the silo first).");
        if (silos.Length > 0)
            notes.Add($"Own cities with a built active Extension_Base_MissileSilo right now: {string.Join(", ", silos.Take(8).Select(s => $"{s.Name}(cityId={s.SettlementGuid})"))}{(silos.Length > 8 ? $" (+{silos.Length - 8} more)" : "")}. Queue missiles there after verifying a free silo slot via view_panel(tab=\"military\", targetId=\"air\").");
        return " " + string.Join(" ", notes);
    }

    private static int TileIndex(EmpireCompleteHumanView view, RequestedBuildItem entry, bool districtPreview=false)
    {
        if (entry.X is not int x || entry.Y is not int y)
            throw new QueueInputException("MissingCoordinates", $"Choose x and y for {entry.ItemName} in the city placement preview.")
            {
                MenuRecheck=districtPreview
                    ? " Use read-only map_city with the same cityId, previewItem set to this item and compact=true. "+
                      "Omit x,y on this read. Follow any next page with unchanged filters. Candidates do not guarantee placement."
                    : ""
            };
        int width = view.Meta.WorldWidth;
        if (x < 0 || y < 0 || x >= width || y >= view.Meta.WorldHeight || (long)y * width + x > int.MaxValue)
            throw new QueueInputException("OutOfBounds", "Choose a site within this game world.");
        return y * width + x;
    }

    private static int RequireSite(EmpireCompleteHumanView view, SettlementCompleteState city, RequestedBuildItem entry,
        bool districtPreview=false, List<RequestedBuildItem>? requests=null)
    {
        int tile = TileIndex(view,entry,districtPreview);
        var existing = city.Districts.FirstOrDefault(d => d.TileIndex == tile && d.DefinitionName == entry.ItemName);
        if (existing != null)
        {
            string name = OfficialEnglishLocalization.ResolveOfficialTitle(existing.DefinitionName, existing.LocalizedName)
                ?? existing.DefinitionName;
            throw new QueueInputException("SameDistrictAlreadyBuilt",
                $"This city tile ALREADY holds a built {name}. A replacement requires a **different** district type.");
        }
        if (city.ConstructionQueue.FirstOrDefault(q=>q.TargetTileIndex==tile) is {} pending)
            throw new QueueInputException("DuplicateQueuedHex",
                $"This site is already in the queue at [{pending.QueueIndex}] {pending.DefinitionName}. Review that row before editing.");
        var source = city.AvailableConstructions.SingleOrDefault(c => c.DefinitionName == entry.ItemName);
        if (source?.VisibilityConstraint == "True" && source.VisibilityStatus == "Visible" &&
            view.Map.ExploredHexTiles.Any(h => h.TileIndex == tile && h.VisibilityState is "ExploredFogged" or "Detected"))
        {
            if (districtPreview && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))
                throw new QueueInputException("FoggedTileRequiresLiveVision",
                    $"LiveVisible required at every new site for {entry.ItemName}.")
                { MenuRecheck=FogPlacementHint(view,city,source,requests) };
            var choices = source.ValidPlacementTiles.Where(t => CurrentSite(view,city,t.TileIndex,out int zone) &&
                view.Map.ExploredHexTiles.Any(h=>h.TileIndex==t.TileIndex && h.VisibilityState=="LiveVisible") &&
                t.TerritoryIndex == zone && t.Column == t.TileIndex % view.Meta.WorldWidth &&
                t.Row == t.TileIndex / view.Meta.WorldWidth).Select(t => $"({t.Column},{t.Row})[Terr#{t.TerritoryIndex}]");
            var hints = choices.Distinct().ToArray();
            string alternatives = hints.Length==0 ? "Scout the site or inspect the current city map." :
                $"Valid `LiveVisible` hexes right now: {string.Join(", ",hints)}.";
            throw new QueueInputException("FoggedTileRequiresLiveVision",
                $"Cannot place {entry.ItemName} at ({entry.X},{entry.Y}) under fog. {alternatives}");
        }
        if (!CurrentSite(view,city,tile,out _))
            throw new QueueInputException("PlacementUnverified", "Choose an explored tile attached to this city in the current player map.");
        CheckExtractorSelection(view,city,entry.ItemName,tile,false);
        return tile;
    }

    internal static bool CurrentSite(EmpireCompleteHumanView view, SettlementCompleteState city, int tile, out int territory)
    {
        territory = -1;
        var map = view.Map;
        var m = view.Meta;
        if (!map.HexTilesIncluded || tile < 0 || m.WorldWidth <= 0 || tile >= (long)m.WorldWidth*m.WorldHeight) return false;
        var hexes = map.ExploredHexTiles.Where(h => h.TileIndex == tile).Take(2).ToArray();
        if (hexes.Length != 1) return false;
        var h = hexes[0];
        if (!PlayerViewBoundary.ExploredSite(h) || h.Column != tile % m.WorldWidth || h.Row != tile / m.WorldWidth ||
            h.TerritoryIndex < 0 || h.TerritoryIndex!=city.MainTerritoryIndex && !city.AttachedTerritoryIndices.Contains(h.TerritoryIndex)) return false;
        var owners = map.ExploredTerritories.Where(t => t.TerritoryIndex == h.TerritoryIndex).Take(2).ToArray();
        if (owners.Length != 1 || owners[0].OwnerEmpireIndex != m.EmpireIndex ||
            owners[0].SettlementGuid != city.SettlementGuid) return false;
        territory = h.TerritoryIndex;
        return true;
    }

    internal static string FormatConstructibleFailureFlags(string? failureFlags, string? fullFailureFlags)
    {
        var tokens = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddTokens(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            foreach (string part in raw.Split(new[] { ',', '|', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (part.Equals("None", StringComparison.OrdinalIgnoreCase)) continue;
                if (seen.Add(part)) tokens.Add(part);
            }
        }
        AddTokens(failureFlags);
        AddTokens(fullFailureFlags);
        return tokens.Count == 0 ? string.Empty : string.Join(", ", tokens);
    }

    internal static string FormatConstructibleUnavailable(string prefix, string? failureFlags, string? fullFailureFlags)
    {
        string flags = FormatConstructibleFailureFlags(failureFlags, fullFailureFlags);
        return flags.Length == 0 ? prefix : $"{prefix} {flags}";
    }
}
