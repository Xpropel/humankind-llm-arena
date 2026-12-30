using HumankindArena.Contracts;
using HumankindArena.CliHost;

namespace HumankindArena.Orchestrator.Tools;

// Called only after the processor's purchase proof was accepted. A blank
// visible tile has no row in Districts. Missing visibility is not a blank tile.
internal static class ObservedQueuedDistrict
{
    internal static string OnVacantTile(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        SettlementCompleteState old,SettlementCompleteState current,OwnBuyoutCompletionDto proof) =>
        Read(before,after,old,current,proof,false);

    // The owned settlement can list an Exploitation while the map overlay
    // intentionally leaves the district slot blank. Require positive identity
    // continuity on that tile. Never infer a replacement from a missing row.
    internal static string OnExploitationTile(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        SettlementCompleteState old,SettlementCompleteState current,OwnBuyoutCompletionDto proof) =>
        Read(before,after,old,current,proof,true);

    // Shared participation rows have no placement. The already verified
    // parent supplies the only location and district definition we can use.
    internal static string OnParentTile(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        SettlementCompleteState old,SettlementCompleteState current,OwnBuyoutCompletionDto proof,EmpireWideConstructionDto parent) =>
        Read(before,after,old,current,proof,true,parent);

    internal static string OnPopulationPurchase(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        SettlementCompleteState old,SettlementCompleteState current,OwnBuyoutCompletionDto proof) =>
        Read(before,after,old,current,proof,old.Districts?.Any(d=>d?.TileIndex==proof.TileIndex)==true,population:true);

    private static string Read(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        SettlementCompleteState old,SettlementCompleteState current,OwnBuyoutCompletionDto proof,bool conversion,
        EmpireWideConstructionDto? parent=null,bool population=false)
    {
        bool shared=parent!=null;
        string definition=shared?parent!.DefinitionName:proof.DefinitionName;
        if(shared && (!conversion || proof.TileIndex.HasValue || parent!.EmpireIndex!=proof.ViewerEmpireIndex ||
            proof.Project?.DefinitionName!=definition || parent.ParticipationDefinitionName!=proof.DefinitionName ||
            !parent.IsAllocated || parent.VisibleSiteOnly!=false || parent.Status!="InConstruction" ||
            parent.ParticipantsObserved!=true || parent.ParticipatingSettlementGuids is not [var owner] || owner!=old.SettlementGuid ||
            definition is not {Length:>0 and <=120} || definition.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_')))return "";
        if((shared && population) || proof.OrderType!=((shared || population)?"OrderBuyoutConstructionWithPopulationAt":"OrderBuyoutConstructionAt") ||
            (parent?.TileIndex??proof.TileIndex) is not int site || site<0 ||
            proof.ConstructionId==0 || proof.SettlementGuid==0 || old.SettlementGuid!=proof.SettlementGuid ||
            current.SettlementGuid!=old.SettlementGuid || old.Status!="City" || current.Status!="City" ||
            old.TileIndex<0 || current.TileIndex!=old.TileIndex || old.Districts==null || current.Districts==null ||
            old.Districts.Any(d=>d==null || !conversion && d.TileIndex==site) || current.Districts.Any(d=>d==null) ||
            before.Meta.SeatObservationSequence is not >0 || after.Meta.SeatObservationSequence is not >0 ||
            before.Meta.SeatObservationSequence>=after.Meta.SeatObservationSequence ||
            before.Meta.WorldWidth!=after.Meta.WorldWidth || before.Meta.WorldHeight!=after.Meta.WorldHeight ||
            before.Meta.SandboxFrame>=after.Meta.SandboxFrame || !PlayerViewBoundary.SameFrameScope(before,after) ||
            before.Meta.GameId!=proof.GameId || before.Meta.LoadId!=proof.LoadId ||
            before.Meta.EmpireIndex!=proof.ViewerEmpireIndex || before.Meta.Turn!=proof.Turn)return "";
        bool Owned(EmpireCompleteHumanView v,int region)=>region>=0 && v.UnavailableSections?.Count==0 &&
            v.Map.ExploredTerritories?.Where(t=>t?.TerritoryIndex==region).Take(2).ToArray() is [var t] &&
            t.OwnerEmpireIndex==proof.ViewerEmpireIndex && t.SettlementGuid==old.SettlementGuid &&
            t.SettlementCenterTileIndex==old.TileIndex;
        bool Readable(EmpireCompleteHumanView v)=>v.Map?.ExploredHexTiles is {} hex &&
            !hex.Any(c=>c==null) && hex.Count(c=>c.TileIndex==site)==1;
        if(!Readable(before) || !Readable(after) || FieldIdentity.Visible(before,site) is not {} a ||
            FieldIdentity.Visible(after,site) is not {} b || a.VisibleDistrictGuid!=null || a.DistrictName!="" ||
            a.TerritoryIndex!=b.TerritoryIndex || !Owned(before,a.TerritoryIndex) || !Owned(after,b.TerritoryIndex) ||
            b.VisibleDistrictGuid is not ulong guid || guid==0 || b.DistrictName!=definition ||
            !conversion && old.Districts.Any(d=>d.DistrictGuid==guid) ||
            current.Districts.Where(d=>d.TileIndex==site || d.DistrictGuid==guid).Take(2).ToArray() is not [var built] ||
            built.TileIndex!=site || built.DistrictGuid!=guid || built.DefinitionName!=definition ||
            built.Row!=b.Row || built.Column!=b.Column)return "";
        if(conversion){
            if(before.Meta.CapturedAtUtc==default || after.Meta.CapturedAtUtc<=before.Meta.CapturedAtUtc ||
                before.Meta.WorldSeed.HasValue || after.Meta.WorldSeed.HasValue || before.Meta.EmpireIndex<0 ||
                old.Districts.Where(d=>d.TileIndex==site || d.DistrictGuid==guid).Take(2).ToArray()
                    is not [{DefinitionName:"Exploitation",DistrictType:"Exploitation"} priorSite] ||
                priorSite.DistrictGuid!=guid || priorSite.TileIndex!=site ||
                priorSite.Column!=a.Column || priorSite.Row!=a.Row || priorSite.ExtractResource==true ||
                priorSite.InactiveFlags!="None" || built.InactiveFlags!="None" ||
                built.DistrictType!="Extension" || priorSite.DefinitionName==definition ||
                a.Column!=b.Column || a.Row!=b.Row)return "";
        }
        var prior=old.ConstructionQueue;var later=current.ConstructionQueue;
        if(prior==null || later==null || prior.Count!=later.Count+1 ||
            old.ObservedConstructionQueueLength!=prior.Count || current.ObservedConstructionQueueLength!=later.Count ||
            prior.Any(x=>x==null || x.ConstructionId==0) || later.Any(x=>x==null) ||
            prior.Select(x=>x.ConstructionId).Distinct().Count()!=prior.Count ||
            prior[0].QueueIndex!=0 || prior[0].ConstructionId!=proof.ConstructionId ||
            (shared ? prior[0].Category!="EmpireWideConstructionParticipation" || prior[0].TargetTileIndex!=-1 ||
                prior[0].TargetColumn!=-1 || prior[0].TargetRow!=-1 || built.ExtractResource!=false ||
                later.Any(q=>q.DefinitionName==proof.DefinitionName) ||
                before.Map.ExploredHexTiles.Any(c=>c.VisibleDistrictGuid==guid) ||
                after.Map.ExploredHexTiles.Count(c=>c.VisibleDistrictGuid==guid)!=1
                : prior[0].TargetTileIndex!=site || prior[0].TargetColumn!=b.Column || prior[0].TargetRow!=b.Row) ||
            prior[0].DefinitionName!=proof.DefinitionName)return "";
        for(int n=0;n<later.Count;n++){
            var p=prior[n+1];var q=later[n];
            if(q.QueueIndex!=n || p.QueueIndex!=n+1 || p.ConstructionId!=q.ConstructionId ||
                p.DefinitionName!=q.DefinitionName || p.TargetTileIndex!=q.TargetTileIndex ||
                p.TargetColumn!=q.TargetColumn || p.TargetRow!=q.TargetRow)return "";
        }
        if(shared)
        {
            string nextHead=later.Count==0?"empty":later[0].ConstructionId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return $"Project district ({b.Column},{b.Row}) {definition} districtId={guid} | "+
                $"Completed participation constructionId={proof.ConstructionId} | Queue {prior.Count} -> {later.Count} next={nextHead}";
        }
        if(population){
            if(built.InactiveFlags!="None" || built.ExtractResource!=false || built.DistrictType!="Extension" ||
                before.Map.ExploredHexTiles.Any(c=>c.VisibleDistrictGuid==guid) ||
                after.Map.ExploredHexTiles.Count(c=>c.VisibleDistrictGuid==guid)!=1)return "";
            string nextHead=later.Count==0?"empty":later[0].ConstructionId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string transition=conversion?"Converted exploitation":"New district";
            return $"{transition} ({b.Column},{b.Row}) {definition} districtId={guid} | "+
                $"Completed constructionId={proof.ConstructionId} | Queue {prior.Count} -> {later.Count} next={nextHead}";
        }
        string next="";
        if(later.Count>0 && later[0].DefinitionName==proof.DefinitionName){
            var q=later[0];
            if(q.TargetTileIndex==site || q.TargetTileIndex<0 || after.Meta.WorldWidth<=0 ||
                q.TargetTileIndex/after.Meta.WorldWidth>=after.Meta.WorldHeight ||
                q.TargetRow!=q.TargetTileIndex/after.Meta.WorldWidth ||
                q.TargetColumn!=q.TargetTileIndex%after.Meta.WorldWidth)return "";
            next=$" | Next constructionId={q.ConstructionId} at ({q.TargetColumn},{q.TargetRow})";
        }
        return $"District ({b.Column},{b.Row}) now {proof.DefinitionName} | Purchased constructionId={proof.ConstructionId} districtId={guid}"+
            next+ObservedExtractor.QueuedLedger(before,after,old,proof,guid);
    }
}
