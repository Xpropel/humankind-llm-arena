using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A luxury manufactory replaces a working resource extractor in place.
    // Neither the ordinary empty-site rule nor a queued buyout describes this case.
    const string PriorLuxury="Extension_Base_Luxury";
    sealed record LuxuryReading(string Key,string Ledger,int Deposit,int Territory,decimal Produced,decimal Total);
    static CashSite? ReadLuxuryUpgrade(ActionWitness w,CashPurchase c,J choice,J selected,string id,decimal price)
    {
        const string prefix="Extension_Wondrous_";
        if(!c.Item.StartsWith(prefix,StringComparison.Ordinal) || c.Tile is not int tile ||
           c.Queued || c.Influence!=0 || !PositiveId(id) || !UniqueKeys(choice) || !UniqueKeys(selected) ||
           !choice.B("ExtractResource") || !choice.B("IsWondrous") ||
           choice.List("RequiredResources").ToArray() is not [var need] ||
           need.P("IsStrategic").ValueKind!=JsonValueKind.False || need.P("MinimalLevelAccess").D() is not decimal minimum ||
           minimum<=0 || minimum>=int.MaxValue || decimal.Truncate(minimum)!=minimum ||
           need.P("OptimalLevelAccess").D()!=minimum || !HasRows(c.Last,"AvailableConstructions") ||
           c.Last.List("AvailableConstructions").Any(x=>!UniqueKeys(x) ||
               c.Item.Equals(x.S("DefinitionName"),StringComparison.OrdinalIgnoreCase)))return null;
        string key=c.Item[prefix.Length..],ledger=need.S("ResourceDefinitionName");
        if(key.Length!=10 || !key.StartsWith("Resource",StringComparison.Ordinal) || !key[8..].All(char.IsAsciiDigit) ||
           need.S("ResourceName")!=key || ledger!="Luxury"+key[8..] || choice.S("ExtractorResourceName")!=ledger ||
           choice.S("ExtractorPoiConstraint")!="Authorized")return null;
        int area=selected.I("TerritoryIndex"),width=w.Before.P("Meta").I("WorldWidth"),height=w.Before.P("Meta").I("WorldHeight");
        int scale=w.Before.P("Economy").I("FixedPointScale");
        bool At(J x)=>x.I("TileIndex")==tile || x.I("Column")==selected.I("Column") && x.I("Row")==selected.I("Row");
        bool Facility(J d)=>At(d) || d.P("DistrictGuid").Value()==id;
        LuxuryReading? End(J view,J town,bool upgraded,out decimal influence)
        {
            influence=0;
            var m=view.P("Meta");var map=view.P("Map");var e=view.P("Economy");
            string def=upgraded?c.Item:PriorLuxury;
            if(!UniqueKeys(view) || !m.B("IsAlive") || m.S("BridgeVersion")!="0.6.20" ||
               m.P("WorldSeed").ValueKind!=JsonValueKind.Null || m.I("NumberOfMajorEmpires")<=w.Seat ||
               !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
               !map.B("HexTilesIncluded") || !ExactSite(town,town,width,height) || town.S("CityFlags")!="None" ||
               town.P("SettlementGuid").ValueKind!=JsonValueKind.Number || !town.B("IsAbleToProduce") ||
               e.I("FixedPointScale")!=scale || NativeDecimal(e.P("InfluenceStockRaw"),scale) is not decimal funds ||
               e.P("InfluenceStockExact").D()!=funds ||
               view.List("Settlements").Any(s=>At(s) || !HasRows(s,"Districts") ||
                   s.List("Districts").Any(d=>d.ValueKind!=JsonValueKind.Object)) ||
               view.List("Settlements").Count(s=>s.I("TileIndex")==town.I("TileIndex"))!=1 ||
               view.List("Settlements").SelectMany(s=>s.List("Districts")).Count(Facility)!=1 ||
               town.List("Districts").Where(Facility).Take(2).ToArray() is not [var d] ||
               d.P("DistrictGuid").ValueKind!=JsonValueKind.Number || d.P("DistrictGuid").Value()!=id ||
               d.I("TileIndex")!=tile || !ExactSite(d,selected,width,height) || d.S("InactiveFlags")!="None" ||
               d.S("Status")!="None" || d.S("DistrictType")!="Extension" || d.S("ConstructibleType")!="ExtensionDistrict" ||
               d.S("DefinitionName")!=def || !d.B("ExtractResource") || !IsReadyFlag(d,"IsWondrous") || d.B("IsWondrous")!=upgraded ||
               (upgraded ? d.S("ExtractorResourceName")!=ledger || d.S("ExtractorPoiConstraint")!="Authorized" :
                  d.S("ExtractorPoiConstraint")!="AnyLuxuryDeposit" || d.P("ExtractorResourceName").Known()) ||
               map.List("ExploredTerritories").Where(x=>x.I("TerritoryIndex")==area).Take(2).ToArray() is not [var land] ||
               !land.B("IsOwnedByCity") || land.I("OwnerEmpireIndex")!=w.Seat || land.S("SettlementStatus")!="City" ||
               land.P("SettlementGuid").Value()!=c.City || land.I("SettlementCenterTileIndex")!=town.I("TileIndex") ||
               town.List("AttachedTerritoryIndices").Count(z=>z.D()==area)!=1 ||
               map.List("ExploredHexTiles").Where(x=>At(x) || x.P("VisibleDistrictGuid").Value()==id)
                   .Take(2).ToArray() is not [var h] || h.S("VisibilityState")!="LiveVisible" ||
               h.S("DistrictName")!=def || h.P("VisibleDistrictGuid").ValueKind!=JsonValueKind.Number ||
               h.P("VisibleDistrictGuid").Value()!=id || h.I("TerritoryIndex")!=area || h.I("TileIndex")!=tile ||
               !ExactSite(h,selected,width,height) || h.S("ResourceDepositName")!=key || h.I("ResourceDepositIndex")<0)return null;
            int dep=h.I("ResourceDepositIndex");
            if(map.List("ExploredHexTiles").Count(x=>x.I("ResourceDepositIndex")==dep)!=1 ||
               town.List("DepositDevelopmentOptions").Where(x=>At(x)||x.I("DepositIndex")==dep).Take(2).ToArray() is not [var opt] ||
               !opt.B("AlreadyExtracted") || opt.P("IsStrategic").ValueKind!=JsonValueKind.False || opt.I("DepositIndex")!=dep ||
               opt.I("TerritoryIndex")!=area || opt.I("TileIndex")!=tile || !ExactSite(opt,selected,width,height) ||
               opt.S("ResourceName")!=key || opt.S("NormalizedResourceId")!=ledger || opt.S("ExtractorDefinitionName")!=PriorLuxury ||
               e.List("Resources").Where(r=>r.S("MapResourceName")==key || r.S("Name")==ledger ||
                   r.S("WondrousDefinitionName")==c.Item).Take(2).ToArray() is not [var own] ||
               own.S("MapResourceName")!=key || own.S("Name")!=ledger || own.S("WondrousDefinitionName")!=c.Item ||
               !own.B("IsDiscovered") || !own.B("HasAppeared") || own.P("IsStrategic").ValueKind!=JsonValueKind.False ||
               own.P("HaveGodAccess").ValueKind!=JsonValueKind.False ||
               own.P("ProducedAccessCount").D() is not decimal produced || produced<=0 ||
               own.P("TotalAccessCountExact").D() is not decimal total || total<minimum ||
               own.P("TotalAccessCount").D()!=total || decimal.Round(total,3)!=total || decimal.Round(produced,3)!=produced)return null;
            influence=funds;
            return new(key,ledger,dep,area,produced,total);
        }
        var first=End(w.Before,c.First,false,out var before);
        var last=End(w.After,c.Last,true,out var after);
        return first==null || first!=last || before!=after ? null :
            new CashSite(c,id,true,price,before){Luxury=first};
    }

    static bool? NativeLuxury(SimulationWitness s,J view,J home,J city,CashSite site,LuxuryReading r,bool done)
    {
        var v=s.Actual;
        if(ExtractorSchema(s.Snapshot)!=1 || v.I("ExtractorReadback")!=1 ||
           v.I("UnlistedExtractorReadback")!=1 || !HasRows(city,"UnlistedExtractors") ||
           city.List("UnlistedExtractors").Any() || city.P("SuspendedExtractorIdentity").Known() ||
           site.Order.Tile is not int tile || !HasRows(v,"Settlements") ||
           v.List("Settlements").Any(c=>!HasRows(c,"Extractors")))return null;
        bool Related(J d)=>d.P("Id").Value()==site.District || d.I("Column")==tile%s.Width && d.I("Row")==tile/s.Width;
        string aligned=AlignFacility(city,home,view.P("Economy"),s.Width,s.Height,s.Scale,view);
        if(aligned!="Match")return aligned=="Mismatch"?false:null;
        if(v.List("Settlements").SelectMany(c=>c.List("Extractors")).Count(Related)!=1 ||
           city.List("Extractors").Where(Related).Take(2).ToArray() is not [var row] ||
           row.P("Id").ValueKind!=JsonValueKind.Number || row.P("Id").Value()!=site.District ||
           row.I("Column")!=tile%s.Width || row.I("Row")!=tile/s.Width || row.I("Territory")!=r.Territory ||
           row.S("Definition")!=(done?site.Order.Item:PriorLuxury) || row.S("Inactive")!="None" ||
           row.S("Ledger")!=r.Ledger || row.S("Resource")!=r.Key ||
           NativeDecimal(row.P("LocalProduced"),s.Scale) is not decimal local || local<=0 || local>r.Produced ||
           NativeDecimal(row.P("DepositAmount"),s.Scale)!=local || NativeDecimal(row.P("Produced"),s.Scale)!=r.Produced ||
           NativeDecimal(row.P("Access"),s.Scale)!=r.Total)return false;
        return true;
    }
}
