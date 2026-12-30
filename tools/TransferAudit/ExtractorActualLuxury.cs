using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // This comparison is restricted to the already built, visible district.
    // Do not reuse it to authorize a purchase or price a menu entry.
    static bool ActualLuxury(J view,J town,J native,J card,J menu,int width,int height){
        var m=view.P("Meta");string city=town.P("SettlementGuid").Value(),key=native.P("Id").Value();
        var map=view.P("Map");int tile=card.I("TileIndex"),territory=native.I("Territory");
        if(m.I("Turn")<=0 || m.I("EmpireIndex")<0 || m.I("SandboxFrame")<0 || m.I("SeatObservationSequence")<=0 ||
            !m.B("IsAlive") || m.P("WorldSeed").Known() || string.IsNullOrWhiteSpace(m.S("GameId")) ||
            string.IsNullOrWhiteSpace(m.S("LoadId")) || m.S("BridgeVersion")!="0.6.20" || m.I("WorldWidth")!=width ||
            m.I("WorldHeight")!=height || !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
            !map.B("HexTilesIncluded") || !PositiveId(city) || town.S("Status")!="City" || !card.B("IsWondrous") ||
            !card.B("ExtractResource") || card.S("InactiveFlags")!="None" || native.S("Inactive")!="None" ||
            !menu.B("AlreadyExtracted") || menu.P("IsStrategic").ValueKind!=JsonValueKind.False ||
            menu.I("DepositIndex")<0 || menu.S("ExtractorDefinitionName")!="Extension_Base_Luxury" ||
            card.S("DefinitionName")==menu.S("ExtractorDefinitionName") ||
            territory!=town.I("MainTerritoryIndex") && !town.List("AttachedTerritoryIndices").Any(x=>x.D()==territory) ||
            !HasRows(view,"Settlements") || view.List("Settlements").Count(c=>c.P("SettlementGuid").Value()==city)!=1 ||
            view.List("Settlements").Any(c=>!HasRows(c,"Districts")) ||
            view.List("Settlements").SelectMany(c=>c.List("Districts")).Count(d=>d.I("TileIndex")==tile ||
                d.P("DistrictGuid").Value()==key)!=1 ||
            town.List("DepositDevelopmentOptions").Count(x=>x.I("DepositIndex")==menu.I("DepositIndex"))!=1 ||
            map.List("ExploredHexTiles").Where(x=>x.I("TileIndex")==tile).Take(2).ToArray() is not [var here] ||
            here.S("VisibilityState")!="LiveVisible" || !ExactSite(native,here,width,height) || here.I("TerritoryIndex")!=territory ||
            here.P("VisibleDistrictGuid").Value()!=key || here.S("DistrictName")!=native.S("Definition") ||
            here.S("ResourceDepositName")!=native.S("Resource") || here.I("ResourceDepositIndex")!=menu.I("DepositIndex") ||
            map.List("ExploredTerritories").Where(x=>x.I("TerritoryIndex")==territory).Take(2).ToArray() is not [var area] ||
            area.I("OwnerEmpireIndex")!=m.I("EmpireIndex") || area.P("SettlementGuid").Value()!=city)return false;
        return card.S("ExtractorPoiConstraint") switch{
            "Authorized"=>card.S("ExtractorResourceName")==native.S("Ledger") &&
                native.S("Definition")=="Extension_Wondrous_"+native.S("Resource"),
            "AnyLuxuryDeposit"=>card.S("ExtractorResourceName")=="Any" &&
                native.S("Definition").StartsWith("Extension_ArtificialWonder_",StringComparison.Ordinal),
            _=>false
        };
    }
}