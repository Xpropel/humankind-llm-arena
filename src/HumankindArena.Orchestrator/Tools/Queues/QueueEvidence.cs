using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class EditableQueueToolHandler
{
    private sealed record Slot(string Definition, int Tile, ulong Id);

    private static bool ReadQueue(EmpireCompleteHumanView view, ulong city, bool research, out List<Slot> rows,
        EmpireCompleteHumanView? previous = null)
    {
        rows = new();
        if (research)
        {
            if (view?.Technology?.Queue == null || view.Technology.QueueObserved == false) return false;
            var t = view.Technology;
            if (t.AllTechnologies == null || t.AllTechnologies.Any(n => n == null || n.Prerequisites?.Any(p => p == null) == true) ||
                t.QueueConstraints?.Any(link => link == null) == true || t.Queue.Any(x => x == null) ||
                t.QueueViewerEmpireIndex is int viewer && viewer != view.Meta.EmpireIndex) return false;
            // Legacy pairs may omit all publication metadata. Once present it must
            // still identify a queue visible to this player on the returned page.
            if (previous?.Technology?.QueueObserved == true && t.QueueObserved != true ||
                (t.QueueObserved.HasValue || t.QueueSource != null || t.QueueViewerEmpireIndex.HasValue) &&
                !HumankindArena.CliHost.ResearchQueueTiming.Observed(view))
                return false;
            foreach (var row in view.Technology.Queue.OrderBy(x => x.QueueIndex))
            {
                if (row.QueueIndex != rows.Count || string.IsNullOrWhiteSpace(row.DefinitionName)) return false;
                rows.Add(new(row.DefinitionName,-1,0));
            }
            return rows.DistinctBy(r => r.Definition).Count() == rows.Count;
        }
        if (view?.Settlements == null || city == 0) return false;
        var cities = view.Settlements.Where(s => s != null && s.SettlementGuid == city).Take(2).ToList();
        if (cities.Count != 1 || cities[0].ConstructionQueue == null) return false;
        if (cities[0].ConstructionQueue.Any(x => x == null)) return false;
        foreach (var row in cities[0].ConstructionQueue.OrderBy(x => x.QueueIndex))
        {
            if (row.QueueIndex != rows.Count || row.ConstructionId == 0 || string.IsNullOrWhiteSpace(row.DefinitionName))
                return false;
            rows.Add(new(row.DefinitionName,row.TargetTileIndex,row.ConstructionId));
        }
        return rows.DistinctBy(r => r.Id).Count() == rows.Count;
    }

    private static bool SiteStarted(EmpireCompleteHumanView before, EmpireCompleteHumanView after,
        ulong city, string name, int tile, List<Slot> start, List<Slot> finish)
    {
        int viewer = before.Meta.EmpireIndex;
        var target = after.Settlements?.SingleOrDefault(c => c != null && c.SettlementGuid == city);
        if (target == null || !CurrentSite(after,target,tile,out _)) return false;
        var beforeEwc = before.WondersAndProjects?.EmpireWideConstructions;
        var afterEwc = after.WondersAndProjects?.EmpireWideConstructions;
        if (beforeEwc == null || afterEwc == null) return false;
        bool Active(EmpireWideConstructionDto? p) => p != null && p.EmpireIndex == viewer && p.DefinitionName == name &&
            p.IsAllocated && p.Status is "InConstruction" or "Freezed";
        if (beforeEwc.Any(Active)) return false;
        var matching = afterEwc.Where(Active).Take(2).ToArray();
        if (matching.Length != 1 || matching[0].TileIndex != tile) return false;
        var work = matching[0];
        if (before.WondersAndProjects?.ArtificialWonders?.Any(w => w != null && w.DefinitionName == name) == true)
        {
            var wonders = after.WondersAndProjects?.ArtificialWonders?.Where(w => w != null && w.DefinitionName == name).Take(2).ToList();
            if (wonders == null || wonders.Count != 1 || !wonders[0].IsInConstruction || wonders[0].BuiltTileIndex != tile ||
                wonders[0].PlacementSettlementGuid != city || wonders[0].ClaimedByEmpireIndex != viewer ||
                wonders[0].ParticipationDefinitionName != work.ParticipationDefinitionName) return false;
        }
        // Some rulesets also add the starter's participation row. The site itself
        // and the optional engine side effect are observed without dispatching a second order.
        if (start.SequenceEqual(finish)) return true;
        return work.ParticipatingSettlementGuids != null &&
            work.ParticipatingSettlementGuids.Count(id => id == city) == 1 &&
            AddedRow(start,finish,work.ParticipationDefinitionName,null,null);
    }

    private static bool AddedRow(List<Slot> start, List<Slot> finish, string name, int? tile, bool? top)
    {
        if (finish.Count != start.Count + 1 || string.IsNullOrWhiteSpace(name)) return false;
        for (int i=0; i<finish.Count; i++)
        {
            if (top.HasValue && i != (top.Value ? 0 : start.Count)) continue;
            var row = finish[i];
            if (row.Definition != name || tile.HasValue && tile != row.Tile ||
                row.Id != 0 && start.Any(s => s.Id == row.Id)) continue;
            if (finish.Where((_,position) => position != i).SequenceEqual(start)) return true;
        }
        return false;
    }

    // Native AddLockedTechnologyToQueue can add or reposition an engine-selected
    // parent chain. Every additional entry must be linked to the requested child
    // in this seat's later queue. An unrelated change remains unconfirmed.
    private static bool NativeResearchPath(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        List<Slot> start,List<Slot> finish,string requested,bool top)
    {
        var links=after.Technology.QueueConstraints;
        if (before.Technology.QueueSource==ResearchVisibility.Department &&
            (!BoundResearch(before) || !BoundResearch(after) ||
                !Links(before).SequenceEqual(Links(after).Take(before.Technology.QueueConstraints.Count))))return false;
        if(links==null || links.Count==0 || string.IsNullOrWhiteSpace(requested) ||
            start.Any(t=>t.Definition==requested) || finish.Count<=start.Count ||
            before.Technology.AllTechnologies.Count(n=>n.DefinitionName==requested &&
                n.State=="LockedByTechnology" && n.IsInQueue==false)!=1)return false;
        var old=start.Select(x=>x.Definition).ToList();
        var order=finish.Select(x=>x.Definition).ToList();
        if(!order.Contains(requested) || !old.All(order.Contains))return false;
        var chain=new List<string>{requested};
        var parents=links.ToLookup(l=>l.Child,l=>l.Parent,StringComparer.Ordinal);
        while(parents[chain[^1]].Any())
        {
            var next=parents[chain[^1]].Take(2).ToArray();
            if(next.Length!=1 || string.IsNullOrWhiteSpace(next[0]) || chain.Contains(next[0]) ||
                !order.Contains(next[0]) || order.IndexOf(next[0])>=order.IndexOf(chain[^1]))return false;
            var item=after.Technology.AllTechnologies.Where(t=>t.DefinitionName==chain[^1]).Take(2).ToArray();
            if(item.Length!=1 || item[0].IsInQueue!=true || item[0].Prerequisites?.Contains(next[0])!=true)return false;
            chain.Add(next[0]);
            if(!top && old.Contains(next[0]))break;
        }
        if(chain.Count<2 || chain.Any(n=>after.Technology.AllTechnologies.Count(t=>t.DefinitionName==n && t.IsInQueue==true)!=1))
            return false;
        if (before.Technology.QueueSource==ResearchVisibility.Department)
        {
            var added=Links(after).Skip(before.Technology.QueueConstraints.Count);
            if (!added.SequenceEqual(chain.Skip(1).Zip(chain,(parent,child)=>(parent,child))
                .Where(pair=>!old.Contains(pair.child))))return false;
        }
        chain.Reverse();
        var expected=top ? chain.Concat(old.Where(t=>!chain.Contains(t))) : old.Concat(chain.Where(t=>!old.Contains(t)));
        return expected.SequenceEqual(order);
    }

    // ReadQueue already established one settlement and a unique ordered row list.
    // A missing queue buffer can still leave a default empty list. Use its count
    // only as receipt evidence, never to suppress a requested first dispatch.
    private static bool CityEditCounts(EmpireCompleteHumanView before, EmpireCompleteHumanView after,
        GameActionCommandDto cmd, ulong id)
    {
        if (!HumankindArena.CliHost.ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) ||
            cmd.ActionType is not ("enqueue_construction" or "remove_construction" or "reorder_construction" or "leave_shared_project") ||
            cmd.ActionType=="enqueue_construction" && cmd.Parameters.TryGetValue("constructibleName",out var selected) &&
            selected=="ConstructibleAction_RazeDistrict")
            return true;
        static bool Supported(SettlementCompleteState c) => c.ObservedConstructionQueueLength is int n
            ? n==c.ConstructionQueue.Count : c.ConstructionQueue.Count>0;
        var a=before.Settlements.Single(c=>c?.SettlementGuid==id);
        var b=after.Settlements.Single(c=>c?.SettlementGuid==id);
        return a.Status!="City" || b.Status=="City" && Supported(a) && Supported(b);
    }

    // Each receipt binds exactly one order to two consecutive observations. A larger
    // queue, a consumed resource or a different project alone cannot prove success.
    internal static bool MatchesQueueEdit(EmpireCompleteHumanView before, EmpireCompleteHumanView after,
        IReadOnlyList<GameActionCommandDto> edits, bool research)
    {
        if (before?.Meta == null || after?.Meta == null || edits == null || edits.Count != 1 ||
            !PlayerViewBoundary.SameFrameScope(before,after) ||
            string.IsNullOrEmpty(before.Meta.GameId) || string.IsNullOrEmpty(before.Meta.LoadId) ||
            before.Meta.SandboxFrame >= after.Meta.SandboxFrame ||
            before.UnavailableSections == null || after.UnavailableSections == null ||
            before.UnavailableSections.Count != 0 || after.UnavailableSections.Count != 0) return false;
        var cmd = edits[0];
        var p = cmd.Parameters;
        ulong city = 0;
        if (!research && !ulong.TryParse(p.GetValueOrDefault("settlementGuid"),out city)) return false;
        if (!ReadQueue(before,city,research,out var start) || !ReadQueue(after,city,research,out var finish,before)) return false;
        if (!research && !CityEditCounts(before,after,cmd,city))return false;
        if(!research && cmd.ActionType is ("remove_construction" or "reorder_construction") &&
            (!HumankindArena.CliHost.RepeatedQueueRows.CanIndex(before,city) ||
             !HumankindArena.CliHost.RepeatedQueueRows.CanIndex(after,city)))return false;
        if (cmd.ActionType is "leave_shared_project" or "clear_technologies" or "clear_constructions" or "remove_construction" or
            "remove_technology_at" or "remove_technology" or "move_technology" or "reorder_construction" &&
            PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion) &&
            (!p.TryGetValue(QueueIdentity.Field,out var original) || string.IsNullOrEmpty(original) ||
             original!=QueueIdentity.For(before,research ? null : city)))return false;
        bool Index(string key,out int i) => int.TryParse(p.GetValueOrDefault(key),out i) && i>=0 && i<start.Count;
        string name = p.GetValueOrDefault(research ? "technologyName" : "constructibleName") ?? "";
        int tile = -1;
        if (p.ContainsKey("tileIndex") && (!int.TryParse(p["tileIndex"],out tile) || tile<0)) return false;
        if (cmd.ActionType == "start_empire_wide_construction" && !research)
            return tile >= 0 && !p.ContainsKey("atTop") && SiteStarted(before,after,city,name,tile,start,finish);
        if (!research && cmd.ActionType == "enqueue_construction" && name == "ConstructibleAction_RazeDistrict" && tile >= 0)
            return MatchesRazeDistrictEdit(before, after, city, name, tile, p, start, finish);
        if (start.SequenceEqual(finish))
        {
            return research && cmd.ActionType == "move_technology" &&
                   before.Technology.QueueSource == ResearchVisibility.Department &&
                   IsVerifiedResearchMoveNoOp(before, after, start, finish, cmd, out _);
        }

        switch(cmd.ActionType)
        {
            case "clear_technologies" when research:
            case "clear_constructions" when !research:
                return finish.Count == 0;
            case "buyout_construction" when !research:
                if (!Index("constructionIndex",out int bought) || !ulong.TryParse(p.GetValueOrDefault("constructionId"),out var id) ||
                    start[bought].Id != id) return false;
                start.RemoveAt(bought);
                break;
            case "remove_technology" when research:
                return ResearchRemoved(before,after,start,finish,start.FindIndex(row=>row.Definition==name));
            case "remove_construction" when !research:
            case "remove_technology_at" when research:
                if (!Index(research ? "queueIndex" : "constructionIndex",out int remove)) return false;
                if (research)return ResearchRemoved(before,after,start,finish,remove);
                start.RemoveAt(remove);
                break;
            case "reorder_construction" when !research:
            case "move_technology" when research:
                if (!Index("fromIndex",out int from) || !Index("toIndex",out int to)) return false;
                if (research && before.Technology.QueueSource==ResearchVisibility.Department)
                    return ResearchMoved(before,after,start,finish,from,to);
                var row = start[from];
                start.RemoveAt(from);
                start.Insert(to,row);
                break;
            case "leave_shared_project" when !research:
                var was = SharedProjectExit.Find(before,city,name,true);
                var now = SharedProjectExit.Find(after,city,name,false);
                if (!PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion) ||
                    p.Count != 4 || was == null || now == null ||
                    SharedProjectExit.Identity(was) != p.GetValueOrDefault(SharedProjectExit.Field) ||
                    SharedProjectExit.Identity(was) != SharedProjectExit.Identity(now) ||
                    !was.ParticipatingSettlementGuids.Where(x=>x!=city).OrderBy(x=>x)
                        .SequenceEqual(now.ParticipatingSettlementGuids.OrderBy(x=>x))) return false;
                // Native processing removes the last match, then returns. Require
                // the UI's unambiguous single match and preserve all other rows.
                if (start.RemoveAll(x=>x.Definition==name) != 1) return false;
                break;
            case "participate_shared_project" when !research:
                var ewcBefore = before.WondersAndProjects?.EmpireWideConstructions;
                var ewcAfter = after.WondersAndProjects?.EmpireWideConstructions;
                if (ewcBefore == null || ewcAfter == null) return false;
                bool Own(EmpireWideConstructionDto? w) => w != null && w.EmpireIndex == before.Meta.EmpireIndex &&
                    w.IsAllocated && w.ParticipationDefinitionName == name && w.Status is "InConstruction" or "Freezed";
                var activeBefore = ewcBefore.Where(Own).Take(2).ToArray();
                var activeAfter = ewcAfter.Where(Own).Take(2).ToArray();
                if (p.Count != 2 || activeBefore.Length != 1 || activeAfter.Length != 1) return false;
                var beforeRow = activeBefore[0];
                var afterRow = activeAfter[0];
                var beforeIds = beforeRow.ParticipatingSettlementGuids;
                var afterIds = afterRow.ParticipatingSettlementGuids;
                return !string.IsNullOrWhiteSpace(beforeRow.DefinitionName) &&
                    beforeRow.ParticipantsObserved != false && afterRow.ParticipantsObserved != false &&
                    afterRow.DefinitionName == beforeRow.DefinitionName &&
                    afterRow.TileIndex == beforeRow.TileIndex &&
                    beforeIds != null && afterIds != null &&
                    !beforeIds.Contains(0UL) && !afterIds.Contains(0UL) &&
                    beforeIds.Distinct().Count() == beforeIds.Count &&
                    afterIds.Distinct().Count() == afterIds.Count &&
                    !beforeIds.Contains(city) &&
                    beforeIds.Concat(new[] { city }).OrderBy(id => id).SequenceEqual(afterIds.OrderBy(id => id)) &&
                    AddedRow(start,finish,name,null,null);
            case "enqueue_construction" when !research:
            case "enqueue_technology" when research:
                return !p.ContainsKey("clearQueue") && bool.TryParse(p.GetValueOrDefault("atTop"),out bool top)
                    && (research ? !p.ContainsKey("tileIndex") && ResearchAdded(before,after,start,finish,name,top)
                                 : AddedRow(start,finish,name,tile,top));
            default: return false;
        }
        return start.SequenceEqual(finish);
    }

    // IL-verified (SR29r2_g10_g13_il_dump.txt): ProductionCostDefinition.Type==0 triggers synchronous
    // BuyoutConstruction -> LastConstructionInfo.{ConstructionDefinitionName,TileIndex} with zero persistent queue row.
    private static bool MatchesRazeDistrictEdit(EmpireCompleteHumanView before, EmpireCompleteHumanView after,
        ulong city, string name, int tile, Dictionary<string, string> p, List<Slot> start, List<Slot> finish)
    {
        if (p.TryGetValue("atTop", out string? rawTop) && bool.TryParse(rawTop, out bool top) && AddedRow(start, finish, name, tile, top))
            return true;
        var bRows = before.Settlements.Where(s => s != null && s.SettlementGuid == city).Take(2).ToArray();
        var aRows = after.Settlements.Where(s => s != null && s.SettlementGuid == city).Take(2).ToArray();
        if (bRows.Length != 1 || aRows.Length != 1) return false;
        var bCity = bRows[0];
        var aCity = aRows[0];
        if (bCity.LastConstructionDefinitionName == name && bCity.LastConstructionTileIndex == tile) return false;
        if (aCity.LastConstructionDefinitionName != name || aCity.LastConstructionTileIndex != tile) return false;
        var bDists = bCity.Districts.Where(d => d != null && d.TileIndex == tile && d.DistrictGuid != 0UL).Take(2).ToArray();
        if (bDists.Length != 1) return false;
        var bDist = bDists[0];
        var aDist = aCity.Districts.FirstOrDefault(d => d != null && d.DistrictGuid == bDist.DistrictGuid);
        if (aDist == null) return aCity.MainBoroughRazedFlag == bCity.MainBoroughRazedFlag; // Clearing rubble never flips main-borough flag.
        if (tile == bCity.TileIndex && bCity.MainBoroughRazedFlag != true && aCity.MainBoroughRazedFlag == true) return true; // Fresh CityFlags |= 128 on main borough.
        return aDist.Status != bDist.Status || aDist.DistrictType != bDist.DistrictType ||
               (bDist.RansackHealthRatio.HasValue && aDist.RansackHealthRatio < bDist.RansackHealthRatio);
    }
}
