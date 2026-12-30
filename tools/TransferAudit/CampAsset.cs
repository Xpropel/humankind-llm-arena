using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    sealed record CampAsset(string Owner,string Construction,string Item,string District,int Tile,int X,int Y,int Territory,
        decimal Price,decimal Funds,decimal After,decimal Money,decimal Cash,J Start,J End);
    static bool InfluenceExtension(ActionWitness w)=>w.Kind=="buyout_available_construction" &&
        w.Parameters.S("currency")=="Influence" && w.Args.B("available") && w.Args.S("mode")=="influence" &&
        w.Parameters.S("constructibleName").StartsWith("Extension_",StringComparison.Ordinal);
    static CampAsset? CampOrder(ActionWitness w)
    {
        var a=w.Primary;var p=w.Parameters;var request=w.Args;var proof=a.P("ObservedBuyout");
        var m=w.Before.P("Meta");var n=w.After.P("Meta");
        string id=p.S("settlementGuid"),item=p.S("constructibleName"),construction=proof.P("ConstructionId").Value();
        int x=request.I("x"),y=request.I("y"),width=m.I("WorldWidth"),height=m.I("WorldHeight"),tile=proof.I("TileIndex");
        if(!InfluenceExtension(w) || w.T<=0 || w.Seat<0 || w.Round<1 || !UniqueKeys(a) || !SuccessfulOrder(a) ||
            w.Order!="OrderBuyoutAvailableConstruction" || a.S("OrderType")!=w.Order || a.S("ActionType")!=w.Kind ||
            a.S("ActionId")=="" || a.S("ActionId")!=proof.S("ActionId") || a.I("OutcomeKind")!=1 ||
            !UniqueKeys(p) || !UniqueKeys(request) || !WholeObject(p,4) || !WholeObject(request,6) ||
            !UniqueKeys(proof) || !PositiveId(id) || request.P("cityId").Value()!=id ||
            proof.P("SettlementGuid").D()==null || proof.P("SettlementGuid").Value()!=id ||
            !PositiveId(construction) || proof.P("ConstructionId").D()==null || proof.S("OrderType")!=w.Order ||
            !MemoryName(item) || proof.S("DefinitionName")!=item || request.S("item")!=item ||
            x<0 || y<0 || x>=width || y>=height || tile<0 || x+(long)y*width!=tile || p.S("tileIndex")!=tile.ToString() ||
            proof.I("Turn")!=w.T || proof.I("ViewerEmpireIndex")!=w.Seat || proof.S("GameId")=="" || proof.S("LoadId")=="" ||
            proof.S("OrderCurrencyType")!="Influence" || proof.S("HasBeenBuyWith")!="Influence" ||
            proof.P("MoneyPaidExact").D()!=0 || proof.P("InfluencePaidExact").D() is not decimal price || price<=0 ||
            !proof.B("Completed") || !proof.B("HasBeenBoughtOut") || proof.S("FailureFlags")!="None" ||
            new[]{"Project","PopulationInvested","CompletionPopulationInvestedExact","CompletionMoneyPaidExact"}
                .Any(k=>proof.P(k).ValueKind!=JsonValueKind.Null) ||
            m.I("SandboxFrame")<0 || m.I("SandboxFrame")>=w.Frame || n.I("SandboxFrame")!=w.Frame ||
            m.I("SeatObservationSequence")<=0 || m.I("SeatObservationSequence")>=n.I("SeatObservationSequence") ||
            Stamp(m,"CapturedAtUtc") is not {} first || Stamp(n,"CapturedAtUtc") is not {} last || first>=last ||
            m.P("WorldWrap").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            n.P("WorldWrap").ValueKind!=m.P("WorldWrap").ValueKind)return null;
        bool Read(J view,out J town,out decimal stock,out decimal cash)
        {
            stock=cash=0;town=default;
            var meta=view.P("Meta");var funds=view.P("Economy");int scale=funds.I("FixedPointScale");
            if(meta.I("EmpireIndex")!=w.Seat || meta.I("Turn")!=w.T || meta.I("WorldWidth")!=width || meta.I("WorldHeight")!=height ||
                meta.S("GameId")!=proof.S("GameId") || meta.S("LoadId")!=proof.S("LoadId") ||
                meta.S("BridgeVersion")!="0.6.20" || !meta.B("IsAlive") || meta.P("WorldSeed").ValueKind!=JsonValueKind.Null ||
                !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() || !view.P("Map").B("HexTilesIncluded") ||
                !HasRows(view,"Settlements") || view.List("Settlements").Any(s=>!UniqueKeys(s)) ||
                view.List("Settlements").Where(s=>s.P("SettlementGuid").Value()==id).ToArray() is not [var site] ||
                site.P("SettlementGuid").D()==null || site.S("Status")!="Camp" || site.I("ObservedConstructionQueueLength")!=0 ||
                !HasRows(site,"ConstructionQueue") || site.List("ConstructionQueue").Any() ||
                site.I("TileIndex")==tile || !ExactSite(site,site,width,height) || !HasRows(site,"Districts") ||
                scale!=w.Before.P("Economy").I("FixedPointScale") ||
                NativeDecimal(funds.P("InfluenceStockRaw"),scale) is not decimal local || funds.P("InfluenceStockExact").D()!=local ||
                PlayerCash(view) is not decimal wallet)return false;
            stock=local;cash=wallet;town=site;
            return true;
        }
        if(!Read(w.Before,out var left,out var old,out var money) || !Read(w.After,out var right,out var now,out var balance) ||
            old<price || left.I("TileIndex")!=right.I("TileIndex") ||
            left.List("AvailableConstructions").Where(q=>q.S("DefinitionName")==item).ToArray() is not [var option] ||
            !UniqueKeys(option) || option.S("Category")!="ExtensionDistrict" || !option.B("IsAvailable") ||
            !option.B("IsPositionable") || option.S("FullFailureFlags")!="None" || option.S("FailureFlags")!="None" ||
            !option.B("CanAffordInfluenceBuyout") || option.P("ValidPlacementTilesTruncated").ValueKind!=JsonValueKind.False ||
            option.I("ValidPlacementTilesTotalCount")!=option.List("ValidPlacementTiles").Count() ||
            new[]{"MoneyInstantExact","PopulationInstantExact","InfluenceInstantExact"}.Any(key=>option.P(key).D()!=0) ||
            new[]{"OrderInfluenceBuyoutExact","InfluenceTotalExact","BuyoutInfluenceExact"}.Any(key=>option.P(key).D()!=price) ||
            option.List("ValidPlacementTiles").Where(p=>p.I("TileIndex")==tile).ToArray() is not [var selected] ||
            selected.S("OverbuiltDistrictDefinitionName")!="" || !ExactSite(selected,selected,width,height))return null;
        int area=selected.I("TerritoryIndex");
        if(area<0 || left.List("Districts").Any(r=>r.I("TileIndex")==tile) ||
            right.List("Districts").Where(d=>d.I("TileIndex")==tile).ToArray() is not [var asset] ||
            !ExactSite(asset,selected,width,height) || asset.S("DistrictType")!="Extension" || asset.S("DefinitionName")!=item ||
            asset.P("ExtractResource").ValueKind!=JsonValueKind.False || asset.S("InactiveFlags")!="None")return null;
        string district=asset.P("DistrictGuid").Value();
        if(!PositiveId(district) || asset.P("DistrictGuid").D()==null ||
            left.List("Districts").Any(d=>d.P("DistrictGuid").Value()==district) ||
            right.List("Districts").Count(d=>d.P("DistrictGuid").Value()==district)!=1)return null;
        bool Visible(J map,bool built){
            if(map.List("ExploredHexTiles").Where(d=>d.I("TileIndex")==tile).ToArray() is not [var h] ||
                !ExactSite(h,selected,width,height) || h.I("TerritoryIndex")!=area || h.S("VisibilityState")!="LiveVisible" ||
                map.List("ExploredTerritories").Where(r=>r.I("TerritoryIndex")==area).ToArray() is not [var owner] ||
                owner.I("OwnerEmpireIndex")!=w.Seat || owner.P("SettlementGuid").Value()!=id ||
                owner.I("SettlementCenterTileIndex")!=left.I("TileIndex"))return false;
            return built ? h.P("VisibleDistrictGuid").D()!=null && h.P("VisibleDistrictGuid").Value()==district && h.S("DistrictName")==item :
                h.P("VisibleDistrictGuid").ValueKind==JsonValueKind.Null && h.S("DistrictName")=="";
        }
        return Visible(w.Before.P("Map"),false) && Visible(w.After.P("Map"),true)
            ? new(id,construction,item,district,tile,x,y,area,price,old,now,money,balance,left,right):null;
    }
}
