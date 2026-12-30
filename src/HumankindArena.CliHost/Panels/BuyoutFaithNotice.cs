using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // Supplement to a confirmed conversion only. Never replace an older
    // property with a row sum or assign a simultaneous change to the order.
    public static string CurrentBuyoutFaith(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        SettlementCompleteState previous,SettlementCompleteState current,int site)
    {
        if(before?.Meta is not {IsAlive:true,WorldSeed:null,Turn:>0,EmpireIndex:>=0,EmpireGuid:>0,BridgeVersion:"0.6.20",
              SeatObservationSequence:>0,SandboxFrame:>=0} a || after?.Meta is not {} b ||
           string.IsNullOrWhiteSpace(a.GameId) || string.IsNullOrWhiteSpace(a.LoadId) ||
           a.GameId!=b.GameId || a.LoadId!=b.LoadId || a.EmpireIndex!=b.EmpireIndex || a.EmpireGuid!=b.EmpireGuid ||
           a.Turn!=b.Turn || a.BridgeVersion!=b.BridgeVersion || a.WorldWidth!=b.WorldWidth || a.WorldHeight!=b.WorldHeight ||
           a.WorldWrap!=b.WorldWrap || a.CapturedAtUtc==default || b.CapturedAtUtc<=a.CapturedAtUtc ||
           a.SandboxFrame>=b.SandboxFrame || !(a.SeatObservationSequence<b.SeatObservationSequence) ||
           before.UnavailableSections is not {Count:0} || before.Economy?.FixedPointScale!=1000 ||
           after.Economy?.FixedPointScale!=1000 || previous is not {Status:"City",Districts:{Count:>0 and <=4096} old} ||
           current is not {Districts:{Count:>0 and <=4096} rows} || previous.SettlementGuid!=current.SettlementGuid ||
           previous.TileIndex!=current.TileIndex || previous.Column!=current.Column || previous.Row!=current.Row ||
           previous.MainTerritoryIndex!=current.MainTerritoryIndex || rows.Count-old.Count is <0 or >16 ||
           previous.LiveMeasures?.ExactYields?.Faith is not decimal field || field!=current.LiveMeasures?.ExactYields?.Faith ||
           previous.Yields?.Faith!=(float)field || !BuyoutFaithIdentity(before,previous) || !BuyoutFaithIdentity(after,current) ||
           ListedDistrictFaith(previous)!=field || IndexFaithNotice(after,current) is not {} note ||
           after.Map.ExploredTerritories.Where(t=>t?.TerritoryIndex==current.MainTerritoryIndex).Take(2).ToArray()
               is not [{IsOwnedByCity:true,Claimed:true}])return "";
        var same=rows.ToDictionary(d=>d.TileIndex);
        if(old.Where(d=>d.TileIndex==site).Take(2).ToArray() is not [{DefinitionName:"Exploitation"}] ||
           !same.TryGetValue(site,out var target) || target.DefinitionName?.StartsWith("Extension_",StringComparison.Ordinal)!=true ||
           old.Any(d=>!same.TryGetValue(d.TileIndex,out var r) || r.DistrictGuid!=d.DistrictGuid ||
              r.Row!=d.Row || r.Column!=d.Column || d.TileIndex!=site && d.DefinitionName!=r.DefinitionName))return "";
        if(rows.Count==old.Count && !StableBuyoutFaith(before,after,previous,current,site,same))return "";
        string line=FormattableString.Invariant($"\nCity {current.SettlementGuid}, concurrent readings only. {note}");
        return line.Length<=180?line:"";
    }

    // This branch is reached only for a bound exploitation conversion.
    // Neither a larger row sum nor a smaller one is attributed to the order.
    private static bool StableBuyoutFaith(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        SettlementCompleteState previous,SettlementCompleteState current,int site,
        IReadOnlyDictionary<int,DistrictCompleteState> byTile)
    {
        if(FaithReading(before,previous,false) is not {} old || FaithReading(after,current,true) is not {} now ||
           old.Field!=old.Sum || old.Total!=old.Sum || old.Field!=now.Field || now.Sum!=now.Total ||
           before.Meta.NumberOfMajorEmpires<=before.Meta.EmpireIndex ||
           before.Meta.NumberOfMajorEmpires!=after.Meta.NumberOfMajorEmpires ||
           before.Map.ExploredTerritories.Where(t=>t?.TerritoryIndex==previous.MainTerritoryIndex).Take(2).ToArray()
               is not [{IsOwnedByCity:true,Claimed:true}])return false;
        var target=byTile[site];
        if(before.Map.ExploredHexTiles.Where(t=>t!=null && (t.TileIndex==site || t.Column==target.Column && t.Row==target.Row))
               .Take(2).ToArray() is not [{VisibilityState:"LiveVisible",VisibleDistrictGuid:null,DistrictName:""} a] ||
           after.Map.ExploredHexTiles.Where(t=>t!=null && (t.TileIndex==site || t.Column==target.Column && t.Row==target.Row))
               .Take(2).ToArray() is not [{VisibilityState:"LiveVisible"} b] ||
           a.TileIndex!=site || b.TileIndex!=site || a.Column!=target.Column || a.Row!=target.Row ||
           b.Column!=target.Column || b.Row!=target.Row || a.TerritoryIndex<0 || a.TerritoryIndex!=b.TerritoryIndex ||
           b.VisibleDistrictGuid!=target.DistrictGuid || b.DistrictName!=target.DefinitionName ||
           target.DistrictType!="Extension" || target.InactiveFlags!="None")return false;
        foreach(var v in new[]{before,after})
            if(v.Map.ExploredTerritories.Where(t=>t?.TerritoryIndex==a.TerritoryIndex).Take(2).ToArray()
                    is not [{IsOwnedByCity:true,Claimed:true,SettlementStatus:"City"} area] ||
               area.OwnerEmpireIndex!=v.Meta.EmpireIndex || area.SettlementGuid!=current.SettlementGuid ||
               area.SettlementCenterTileIndex!=current.TileIndex)return false;
        if(before.Map.ExploredHexTiles.Any(t=>t?.VisibleDistrictGuid==target.DistrictGuid) ||
           after.Map.ExploredHexTiles.Count(t=>t?.VisibleDistrictGuid==target.DistrictGuid)!=1)return false;
        int changed=0;
        foreach(var was in previous.Districts)
        {
            var next=byTile[was.TileIndex];
            if(string.IsNullOrWhiteSpace(was.DefinitionName))return false;
            if(was.TileIndex==site)
            {
                if(was.DistrictType!="Exploitation" || was.InactiveFlags!="None" || was.ExtractResource==true ||
                    was.Yields.Faith!=next.Yields.Faith)return false;
            }
            else if(was.Yields.Faith!=next.Yields.Faith)changed++;
        }
        return changed==1;
    }
    private static bool BuyoutFaithIdentity(EmpireCompleteHumanView v,SettlementCompleteState c)
    {
        if(v.Settlements==null || !v.Settlements.Any(t=>ReferenceEquals(t,c)) ||
           v.Settlements.Any(t=>t?.Districts==null || t.Districts.Any(d=>d==null)) ||
           v.Settlements.Count(t=>t.SettlementGuid==c.SettlementGuid || t.TileIndex==c.TileIndex)!=1)return false;
        var ids=c.Districts.Select(d=>d.DistrictGuid).ToHashSet();
        var tiles=c.Districts.Select(d=>d.TileIndex).ToHashSet();
        return !v.Settlements.Where(t=>!ReferenceEquals(t,c)).SelectMany(t=>t.Districts)
            .Any(d=>ids.Contains(d.DistrictGuid) || tiles.Contains(d.TileIndex));
    }
}
