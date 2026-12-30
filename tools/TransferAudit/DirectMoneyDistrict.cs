using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A site chosen from the catalog is a new construction, separate from
    // a purchase of the queue head. Resource sites require their own review.
    static bool DirectMoneyCandidate(ActionWitness w) =>
        w.Kind=="buyout_available_construction" && w.Order=="OrderBuyoutAvailableConstruction" &&
        w.Parameters.S("currency")=="Money" && w.Parameters.P("review").ValueKind==JsonValueKind.Undefined &&
        w.Parameters.S("constructibleName").StartsWith("Extension_",StringComparison.Ordinal) &&
        w.Parameters.P("tileIndex").ValueKind==JsonValueKind.String &&
        w.Primary.At("ObservedBuyout.Project").ValueKind==JsonValueKind.Null;

    sealed record CashSite(CashPurchase Order,string District,bool Retained,decimal Quote,decimal Influence)
    {
        public LuxuryReading? Luxury { get; init; }
    }
    static CashSite? ReadDirectMoney(ActionWitness w)
    {
        var p=w.Parameters;var arg=w.Args;var tag=w.Primary.P("ObservedBuyout");
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        int width=a.I("WorldWidth"),height=a.I("WorldHeight"),scale=w.Before.P("Economy").I("FixedPointScale");
        if(!DirectMoneyCandidate(w) || !WholeObject(p,4) || !WholeObject(arg,6) ||
           !arg.B("available") || w.Phase<0 || w.Round<1 || !UniqueKeys(w.Primary) || !UniqueKeys(tag) ||
           w.Primary.I("OutcomeKind")!=1 || tag.P("ConstructionId").ValueKind!=JsonValueKind.Number ||
           tag.P("SettlementGuid").ValueKind!=JsonValueKind.Number || tag.P("InfluencePaidExact").D()!=0 ||
           new[]{"PopulationInvested","CompletionMoneyPaidExact","CompletionPopulationInvestedExact"}
               .Any(k=>tag.P(k).ValueKind!=JsonValueKind.Null) ||
           width<=0 || height<=0 || (long)width*height>int.MaxValue || scale<=0 ||
           arg.P("x").ValueKind!=JsonValueKind.Number || !arg.P("x").TryGetInt32(out int x) || x<0 || x>=width ||
           arg.P("y").ValueKind!=JsonValueKind.Number || !arg.P("y").TryGetInt32(out int y) || y<0 || y>=height ||
           !PositiveId(a.P("EmpireGuid").Value()) || !SameData(a.P("EmpireGuid"),b.P("EmpireGuid")) ||
           !IsReadyFlag(a,"WorldWrap") || !SameData(a.P("WorldWrap"),b.P("WorldWrap")) ||
           a.I("SeatObservationSequence")<=0 || a.I("SeatObservationSequence")>=b.I("SeatObservationSequence") ||
           Stamp(a,"CapturedAtUtc") is not {} from || !(Stamp(b,"CapturedAtUtc")>from) ||
           ReadCashOrder(w,w.Primary,false,true) is not {Tile:int tile} order ||
           order.Paid<=0 || order.Before-order.After!=order.Paid || order.After<0 ||
           arg.P("cityId").ValueKind is not (JsonValueKind.String or JsonValueKind.Number) ||
           arg.S("item")!=order.Item || p.S("constructibleName")!=order.Item ||
           tile!=y*width+x || p.S("tileIndex")!=tile.ToString(CultureInfo.InvariantCulture) ||
           tag.P("TileIndex").D()!=tile || !MemoryName(order.Item))return null;
        var old=order.First;var now=order.Last;
        if(old.List("AvailableConstructions").Where(c=>order.Item.Equals(c.S("DefinitionName"),StringComparison.OrdinalIgnoreCase))
               .Take(2).ToArray() is not [var choice] || choice.S("DefinitionName")!=order.Item ||
           choice.S("Category")!="ExtensionDistrict" || !choice.B("IsAvailable") || !choice.B("IsPositionable") ||
           choice.P("IsSharedParticipation").ValueKind!=JsonValueKind.False || choice.P("ProviderEmpireIndex").D()!=-1 ||
           choice.S("FailureFlags")!="None" || choice.S("FullFailureFlags")!="None" ||
           !choice.B("CanAffordMoneyBuyout") || choice.P("CanBeBoughtOutWithMoney").ValueKind==JsonValueKind.False ||
           choice.P("MoneyInstantExact").D()!=0 || choice.P("BuyoutMoneyExact").D()!=order.Paid ||
           choice.P("OrderMoneyBuyoutExact").D() is not decimal price || price!=order.Paid ||
           choice.P("ValidPlacementTilesTruncated").ValueKind!=JsonValueKind.False || !HasRows(choice,"ValidPlacementTiles"))return null;
        var options=choice.List("ValidPlacementTiles").ToArray();
        bool At(J t)=>t.I("TileIndex")==tile || t.I("Column")==x && t.I("Row")==y;
        if(options.Length!=choice.I("ValidPlacementTilesTotalCount") ||
           options.Select(o=>o.I("TileIndex")).Distinct().Count()!=options.Length ||
           options.Any(o=>!ExactSite(o,o,width,height)) || options.Where(At).ToArray() is not [var selected] ||
           selected.I("TileIndex")!=tile || selected.I("TerritoryIndex")<0 ||
           selected.P("OverbuiltDistrictDefinitionName").ValueKind!=JsonValueKind.Null ||
           selected.P("Showable").ValueKind==JsonValueKind.False ||
           now.List("Districts").Where(At).ToArray() is not [var built] ||
           built.P("DistrictGuid").ValueKind!=JsonValueKind.Number ||
           !PositiveId(built.P("DistrictGuid").Value()))return null;
        string id=built.P("DistrictGuid").Value();
        if(order.Item.StartsWith("Extension_Wondrous_",StringComparison.Ordinal))
            return ReadLuxuryUpgrade(w,order,choice,selected,id,price);
        bool Identifies(J row)=>At(row) || row.P("DistrictGuid").Value()==id;
        bool retained=old.List("Districts").Any(Identifies);
        int territory=selected.I("TerritoryIndex");
        bool Endpoint(J view,J town,bool done,out decimal influence){
            influence=0;var map=view.P("Map");var m=view.P("Meta");var e=view.P("Economy");
            if(!UniqueKeys(view) || !m.B("IsAlive") || m.S("BridgeVersion")!="0.6.20" ||
               m.P("WorldSeed").ValueKind!=JsonValueKind.Null || m.I("NumberOfMajorEmpires")<=w.Seat ||
               !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
               !map.B("HexTilesIncluded") || !ExactSite(town,town,width,height) || town.S("CityFlags")!="None" ||
               town.P("SettlementGuid").ValueKind!=JsonValueKind.Number ||
               e.I("FixedPointScale")!=scale || NativeDecimal(e.P("InfluenceStockRaw"),scale) is not decimal funds ||
               e.P("InfluenceStockExact").D()!=funds || !town.B("IsAbleToProduce") ||
               view.List("Settlements").Any(z=>At(z) || !HasRows(z,"Districts") || z.List("Districts").Any(d=>d.ValueKind!=JsonValueKind.Object)) ||
               view.List("Settlements").SelectMany(z=>z.List("Districts")).Count(Identifies)!=(done||retained?1:0) ||
               map.List("ExploredTerritories").Where(z=>z.I("TerritoryIndex")==territory).Take(2).ToArray() is not [var land] ||
               !land.B("IsOwnedByCity") || land.I("OwnerEmpireIndex")!=w.Seat || land.S("SettlementStatus")!="City" ||
               land.P("SettlementGuid").Value()!=order.City || land.I("SettlementCenterTileIndex")!=town.I("TileIndex") ||
               map.List("ExploredHexTiles").Where(h=>At(h) || h.P("VisibleDistrictGuid").Value()==id).Take(2).ToArray() is not [var hex] ||
               !ExactSite(hex,selected,width,height) || hex.I("TileIndex")!=tile || hex.I("TerritoryIndex")!=territory ||
               hex.S("VisibilityState")!="LiveVisible" || hex.P("DistrictName").ValueKind!=JsonValueKind.String ||
               hex.S("DistrictName")!=(done?order.Item:"") || (done ?
                    hex.P("VisibleDistrictGuid").ValueKind!=JsonValueKind.Number || hex.P("VisibleDistrictGuid").Value()!=id :
                    hex.P("VisibleDistrictGuid").ValueKind!=JsonValueKind.Null))return false;
            influence=funds;
            if(!done && !retained)return true;
            return town.List("Districts").Where(Identifies).Take(2).ToArray() is [var d] &&
                d.P("DistrictGuid").ValueKind==JsonValueKind.Number && d.P("DistrictGuid").Value()==id &&
                d.I("TileIndex")==tile && ExactSite(d,selected,width,height) && d.S("InactiveFlags")=="None" &&
                d.S("Status")=="None" && d.S("DistrictType")==(done?"Extension":"Exploitation") &&
                d.S("DefinitionName")==(done?order.Item:"Exploitation") &&
                d.S("ConstructibleType")==(done?"ExtensionDistrict":"ExploitationDistrict") &&
                d.P("ExtractResource").ValueKind==(done?JsonValueKind.False:JsonValueKind.Null);
        }
        if(!Endpoint(w.Before,old,false,out var earlier) || !Endpoint(w.After,now,true,out var later) || earlier!=later)return null;
        return new(order,id,retained,price,earlier);
    }
}
