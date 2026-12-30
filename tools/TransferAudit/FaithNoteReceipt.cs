using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A match refers only to this supplemental line in a bound body. Neither
    // a new payment fact nor a proof that any later model acted on the text.
    static string FaithNoticeBody(ActionWitness w,J order,J tool,CashPurchase city,FaithReading meter)
    {
        string proof=w.Primary.S("VerificationMessage"),body=w.Body;
        static bool Mentions(string s)=>s.Contains("Faith",StringComparison.OrdinalIgnoreCase) ||
            s.Contains("concurrent readings",StringComparison.OrdinalIgnoreCase) ||
            s.Contains("shown district rows",StringComparison.OrdinalIgnoreCase);
        if(!Mentions(proof) && !Mentions(body) && !Mentions(order.S("VerificationMessage")))return "NoFieldClaimInPrimary";
        const string unknown="FieldLineUnverified";
        var v=w.After;var m=v.P("Meta");var town=city.Last;
        int start=w.Before.P("Meta").I("SandboxFrame"),width=m.I("WorldWidth"),height=m.I("WorldHeight");
        int center=town.I("TileIndex"),main=town.I("MainTerritoryIndex");
        if(!v.P("Map").B("HexTilesIncluded") || center<0 || main<0 || city.Tile is not int tile ||
           !ExactSite(town,town,width,height) || !ExactSite(city.First,town,width,height) ||
           town.I("TileIndex")!=city.First.I("TileIndex") || city.First.I("MainTerritoryIndex")!=main ||
           v.List("Settlements").Count(t=>t.P("SettlementGuid").Value()==city.City || t.I("TileIndex")==center ||
               t.I("MainTerritoryIndex")==main || t.List("AttachedTerritoryIndices").Any(i=>i.D()==main))!=1 ||
           v.P("Map").List("ExploredHexTiles").Where(t=>t.I("TileIndex")==center ||
               t.I("Column")==town.I("Column") && t.I("Row")==town.I("Row")).Take(2).ToArray() is not [var h] ||
           h.S("VisibilityState")!="LiveVisible" || h.I("TileIndex")!=center || h.I("TerritoryIndex")!=main ||
           !ExactSite(h,town,width,height) ||
           v.P("Map").List("ExploredTerritories").Where(t=>t.I("TerritoryIndex")==main).Take(2).ToArray() is not [var land] ||
           land.I("OwnerEmpireIndex")!=w.Seat || land.P("SettlementGuid").Value()!=city.City ||
           land.I("SettlementCenterTileIndex")!=center || land.S("SettlementStatus")!="City" ||
           !land.B("Claimed") || !land.B("IsOwnedByCity") || meter.Field<0 || meter.Total<0 ||
           town.At("Yields.Faith").D()!=meter.Field || city.First.At("Yields.Faith").D()!=meter.Field ||
           town.At("LiveMeasures.SumOfFaithInSettlement").D()!=meter.Total ||
           town.List("Districts").Any(d=>d.At("Yields.Faith").D() is not >=0))return unknown;
        var district=town.List("Districts").Single(d=>d.I("TileIndex")==tile);
        string? suffix=PlacementSuffix(city,district,width,height,PurchasedDeposit(city,w));
        if(!PurchaseText(body,city,w.Frame) ||
           !CashPacket(w,order,tool,0,1,city,start,suffix,out string supplement) || supplement=="Conflict")return unknown;
        string text=FormattableString.Invariant($"City {city.City}, concurrent readings only. F{w.Frame} | Faith/t field={meter.Field:G29} | City total={meter.Total:G29} | Sum of {meter.Rows} shown district rows={meter.Districts:G29}. Recheck {city.City}:overview.");
        string[] ticket=proof.Split('\n'),rows=body.Split('\n');
        if(text.Length>=180 || ticket.Length<3 || rows.Length<3 || !Mentions(ticket[2]) ||
           !Mentions(rows[2]) || rows.Where((_,i)=>i!=2).Any(Mentions) ||
           !ticket[2].StartsWith("City ",StringComparison.Ordinal))return unknown;
        return ticket[2]==text && rows[2]==text?"FieldLineInBoundBody":"FieldLineDiffers";
    }
}
