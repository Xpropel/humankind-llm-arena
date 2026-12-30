using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

// Read-only notices. No cursor call, new query, legal-order decision or price.
public static class MapOrderNotes
{
    public static string Captured(EmpireCompleteHumanView v,SettlementCompleteState s,int? selected=null)
    {
        if(v?.Meta is not {EmpireIndex:>=0,IsAlive:true,WorldSeed:null,Turn:>0,SandboxFrame:>=0} ||
            v.UnavailableSections?.Count!=0 || !ExpansionQuote.Current(v) ||
            s is not {SettlementGuid:>0,Status:"City",MainTerritoryIndex:>=0,AttachedTerritoryIndices:{} ids,DetachOptions:{Count:>0} options} ||
            v.Settlements?.Where(c=>c?.SettlementGuid==s.SettlementGuid).Take(2).ToArray() is not [var own] ||
            !ReferenceEquals(own,s) || ids.Count!=options.Count+1 || !ids.Contains(s.MainTerritoryIndex) ||
            ids.Distinct().Count()!=ids.Count || options.Any(o=>o==null || o.TerritoryIndex<0 ||
              o.TerritoryIndex==s.MainTerritoryIndex || !ids.Contains(o.TerritoryIndex) ||
              o.CanDetachNow!=false || o.FailureFlags!="SettlementCaptured") ||
            options.Select(o=>o.TerritoryIndex).Distinct().Count()!=options.Count ||
            selected is int id && !options.Any(o=>o.TerritoryIndex==id))return "";
        string check=$"Review current options in view_panel(tab=\"cities\", targetId=\"{s.SettlementGuid}:overview\").";
        if(selected is int territory)return $" cityId={s.SettlementGuid}, territoryId={territory}. No order sent. "+check;
        return $"- cityId={s.SettlementGuid} cannot detach any attached territory now (SettlementCaptured). "+check;
    }

    public static string RememberedCenter(string page,EmpireCompleteHumanView v,int? x,int? y,int limit)
    {
        const string note="\n- Center under fog. No current founding preview here. A move-and-found order still needs the game's settlement cursor to confirm it.";
        if(limit<note.Length || page.Length==0 || page.Length>limit-note.Length || page.StartsWith("ERROR",StringComparison.Ordinal) ||
            v?.Meta is not {IsAlive:true,EmpireIndex:>=0,Turn:>0,WorldSeed:null,WorldWidth:>0,WorldHeight:>0,SandboxFrame:>=0} m ||
            v.UnavailableSections?.Count!=0 || !ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20) ||
            x is not int col || y is not int row || col<0 || col>=m.WorldWidth || row<0 || row>=m.WorldHeight ||
            v.Map?.HexTilesIncluded!=true || v.Map.ExploredHexTiles==null || v.Map.ExploredHexTiles.Any(h=>h==null))return page;
        long index=(long)row*m.WorldWidth+col;
        return v.Map.ExploredHexTiles.Where(h=>h.TileIndex==index || h.Column==col && h.Row==row).Take(2).ToArray()
            is [{VisibilityState:"ExploredFogged"} center] && center.TileIndex==index && center.Column==col && center.Row==row ?
            page+note:page;
    }
}
