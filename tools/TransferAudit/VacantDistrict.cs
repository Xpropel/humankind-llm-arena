using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // CashEvidence binds the native head and the remaining queue. A missing
    // district row alone cannot establish that this was a vacant tile.
    static bool VacantPurchase(CashPurchase c,J first,J last,J end,J district)=>
        PlacementViews(c,first,last,end,district,false);

    // The district roster and visible overlay do not use the same rules
    // for an ordinary Exploitation. A retained object needs proof in both.
    static bool ConvertedPurchase(CashPurchase c,J first,J last)
    {
        if(c.Tile is not int site || !VisiblePurchase(c,last,first) || Vacant(c) ||
            c.Last.List("Districts").Where(d=>d.I("TileIndex")==site).ToArray() is not [var built] ||
            last.P("Map").List("ExploredHexTiles").Where(x=>x.I("TileIndex")==site).ToArray() is not [var cell] ||
            !PlacementViews(c,first,last,cell,built,true))return false;
        J m=first.P("Meta"),n=last.P("Meta");
        if(m.P("WorldSeed").ValueKind!=JsonValueKind.Null || n.P("WorldSeed").ValueKind!=JsonValueKind.Null ||
            m.P("CapturedAtUtc").ValueKind!=JsonValueKind.String || n.P("CapturedAtUtc").ValueKind!=JsonValueKind.String ||
            !m.P("CapturedAtUtc").TryGetDateTimeOffset(out var start) || !n.P("CapturedAtUtc").TryGetDateTimeOffset(out var stop) ||
            start==default || stop<=start || built.S("DistrictType")!="Extension" || built.S("InactiveFlags")!="None")return false;
        string guid=built.P("DistrictGuid").Value();
        return c.First.List("Districts").Where(d=>d.I("TileIndex")==site || d.P("DistrictGuid").Value()==guid).ToArray() is [var old] &&
            old.I("TileIndex")==site && old.P("DistrictGuid").Value()==guid && old.S("DefinitionName")=="Exploitation" &&
            old.S("DistrictType")=="Exploitation" && old.S("InactiveFlags")=="None" &&
            old.P("ExtractResource").ValueKind is JsonValueKind.False or JsonValueKind.Null;
    }
    static bool PlacementViews(CashPurchase c,J first,J last,J end,J district,bool retained)
    {
        if(!c.Queued || c.Tile is not int tile || !HasRows(c.First,"Districts") || !HasRows(c.Last,"Districts") ||
            !first.P("Map").B("HexTilesIncluded") || c.First.List("Districts").Any(d=>d.ValueKind!=JsonValueKind.Object ||
                !retained && (d.I("TileIndex")==tile || d.P("DistrictGuid").Value()==district.P("DistrictGuid").Value())) ||
            c.Last.List("Districts").Count(d=>d.P("DistrictGuid").Value()==district.P("DistrictGuid").Value())!=1 ||
            c.Last.List("Districts").Any(d=>d.ValueKind!=JsonValueKind.Object))return false;
        J m=first.P("Meta"),n=last.P("Meta");int width=m.I("WorldWidth");
        bool Owned(J v)=>HasRows(v,"UnavailableSections") && !v.List("UnavailableSections").Any() &&
            v.P("Map").List("ExploredTerritories").Where(t=>t.I("TerritoryIndex")==end.I("TerritoryIndex")).ToArray() is [var land] &&
            land.I("OwnerEmpireIndex")==m.I("EmpireIndex") && land.P("SettlementGuid").Value()==c.City &&
            land.I("SettlementCenterTileIndex")==c.First.I("TileIndex");
        if(width<=0 || width!=n.I("WorldWidth") || m.I("WorldHeight")!=n.I("WorldHeight") ||
            m.I("SandboxFrame")<0 || n.I("SandboxFrame")<=m.I("SandboxFrame") ||
            m.P("SeatObservationSequence").D() is not decimal seq || seq<=0 || !(n.P("SeatObservationSequence").D()>seq) ||
            m.I("EmpireIndex")<0 || m.I("EmpireIndex")!=n.I("EmpireIndex") || m.I("Turn")<=0 || m.I("Turn")!=n.I("Turn") ||
            m.S("GameId")=="" || m.S("LoadId")=="" || m.S("GameId")!=n.S("GameId") || m.S("LoadId")!=n.S("LoadId") ||
            end.I("TerritoryIndex")<0 || !Owned(first) || !Owned(last))return false;
        return first.P("Map").List("ExploredHexTiles").Where(x=>x.I("TileIndex")==tile).ToArray() is [var start] &&
            start.S("VisibilityState")=="LiveVisible" && start.I("Column")==tile%width && start.I("Row")==tile/width &&
            start.I("TerritoryIndex")==end.I("TerritoryIndex") && start.P("VisibleDistrictGuid").ValueKind==JsonValueKind.Null &&
            start.P("DistrictName").ValueKind==JsonValueKind.String && start.S("DistrictName")=="";
    }

    static bool Vacant(CashPurchase c)=>c.Tile is int tile && HasRows(c.First,"Districts") &&
        !c.First.List("Districts").Any(x=>x.I("TileIndex")==tile);

    static AppliedSite? PurchasedDeposit(CashPurchase c,ActionWitness w)
    {
        int width=w.Before.P("Meta").I("WorldWidth");
        if(!c.Queued || width<=0 || c.Tile is not int site ||
            CheckSite(w.Before,w.Seat,c.City,site,site%width,site/width,c.Item,false,true) is not {} a ||
            CheckSite(w.After,w.Seat,c.City,site,site%width,site/width,c.Item,true) is not {} b ||
            a.Home.S("Status")!="City" || b.Home.S("Status")!="City" || a.Home.I("TileIndex")!=b.Home.I("TileIndex") ||
            a.Money!=c.Before || b.Money!=c.After ||
            new[]{"NormalizedResourceId","ResourceName","DepositIndex","TerritoryIndex"}.Any(k=>a.Deposit.P(k).Value()!=b.Deposit.P(k).Value()))return null;
        return new(c.City,site,site%width,site/width,a.Deposit.S("NormalizedResourceId"),c.Item,c.Paid,c.Influence??0,a,b,"Money");
    }

    static string? PlacementSuffix(CashPurchase c,J district,int width,int height,AppliedSite? site)
    {
        string guid=district.P("DistrictGuid").Value();
        if(width<=0 || height<=0 || !PositiveId(guid) || !PositiveId(c.Construction))return null;
        string s=$" | Purchased constructionId={c.Construction} districtId={guid}";
        var q=c.Last.List("ConstructionQueue").FirstOrDefault();
        if(q.S("DefinitionName")==c.Item){
            int tile=q.I("TargetTileIndex");
            if(tile<0 || tile==c.Tile || tile/width>=height || q.I("TargetRow")!=tile/width || q.I("TargetColumn")!=tile%width ||
                q.I("QueueIndex")!=0 || !PositiveId(q.P("ConstructionId").Value()) || q.P("ConstructionId").Value()==c.Construction)return null;
            s+=$" | Next constructionId={q.P("ConstructionId").Value()} at ({tile%width},{tile/width})";
        }
        if(site!=null)s+=$" | {site.Resource} produced access {Number(site.Initial.Own)} -> {Number(site.Last.Own)}, "+
            $"total access {Number(site.Initial.Total)} -> {Number(site.Last.Total)}";
        return s;
    }
    static bool OnlyTreasury(string body,CashPurchase x,int start,int end)
    {
        var lines=body.Split('\n');
        return lines.Length>=2 && start>=0 && end>start &&
            lines[1]==$"Own cityId={x.City} F{start} -> F{end} | Treasury {Number(x.Before)} -> {Number(x.After)} Money. Other changes may be included." &&
            body.Split("Own cityId=").Length==2 && body.Split("Treasury ").Length==2 &&
            new[]{"Purchased constructionId=","districtId=","Next constructionId=","produced access ","total access ",
                "District (","Added infrastructure "}.All(k=>!body.Contains(k,StringComparison.Ordinal));
    }
}
