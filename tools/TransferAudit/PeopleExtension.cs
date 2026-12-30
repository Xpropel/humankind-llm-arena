using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // The completion event supplies the payment. Population lost between
    // frames only corroborates it. Both zero residents and a new district
    // without a previous Exploitation are legitimate cases.
    sealed record PeopleExtension(string City,string Item,string Key,int Tile,string District,bool Converted,
        int Paid,int Before,int After,decimal Money,decimal Influence,J First,J Last);
    static bool PaidWithPeople(ActionWitness w)=>w.Kind=="buyout_construction" && w.Parameters.S("currency")=="Population" &&
        w.Primary.At("ObservedBuyout.Project").ValueKind==JsonValueKind.Null &&
        w.Primary.At("ObservedBuyout").S("DefinitionName").StartsWith("Extension_",StringComparison.Ordinal);
    static PeopleExtension? ReadPeopleExtension(ActionWitness w)
    {
        var native=w.Primary;var proof=native.P("ObservedBuyout");var selection=w.Parameters;
        string id=selection.S("settlementGuid"),key=proof.P("ConstructionId").Value(),name=proof.S("DefinitionName");
        int tile=proof.I("TileIndex"),paid=proof.I("PopulationInvested");
        if(!PaidWithPeople(w) || w.Order!="OrderBuyoutConstructionWithPopulationAt" || w.Round<1 ||
            !SuccessfulOrder(native) || native.I("OutcomeKind")!=1 || native.S("ActionId")=="" ||
            native.S("OrderType")!=w.Order || proof.S("OrderType")!=w.Order || native.S("ActionType")!=w.Kind ||
            native.S("ActionId")!=proof.S("ActionId") || !UniqueKeys(proof) ||
            !PositiveId(id) || w.Args.P("cityId").Value()!=id || w.Args.S("mode")!="pop" ||
            proof.P("SettlementGuid").D()==null || proof.P("SettlementGuid").Value()!=id ||
            proof.P("ConstructionId").D()==null || !PositiveId(key) || !MemoryName(name) ||
            tile<0 || paid<=0 || proof.I("ViewerEmpireIndex")!=w.Seat || proof.I("Turn")!=w.T ||
            proof.S("HasBeenBuyWith")!="Population" || !proof.B("HasBeenBoughtOut") ||
            !proof.B("Completed") || proof.S("FailureFlags")!="None" ||
            new[]{"OrderCurrencyType","InfluencePaidExact","MoneyPaidExact","CompletionMoneyPaidExact","CompletionPopulationInvestedExact"}
                .Any(k=>proof.P(k).ValueKind!=JsonValueKind.Null))return null;
        var a=OrderedState(w.Before,w.T,w.Seat,id);var b=OrderedState(w.After,w.T,w.Seat,id);
        var m=w.Before.P("Meta");var n=w.After.P("Meta");
        if(a==null || b==null || a.Rows.Length!=b.Rows.Length+1 || !CashSelection(w.Args,selection,a.Rows,name,key,tile) ||
            a.Rows[0].S("Category")!="ExtensionDistrict" || a.Rows.Count(x=>x.P("ConstructionId").Value()==key)!=1 ||
            b.Rows.Any(x=>x.P("ConstructionId").Value()==key) ||
            !a.Rows.Skip(1).Zip(b.Rows).All(x=>SameQueueItem(x.First,x.Second,false)) ||
            a.Rows[0].P("BuyoutPopulationExact").D()!=paid ||
            !a.Rows[0].P("Presentation").B("PopulationButtonVisible") ||
            !a.Rows[0].P("Presentation").B("PopulationAllowed") || !a.Rows[0].P("Presentation").B("PopulationAffordable") || a.Rows[0].P("Presentation").S("FailureFlags")!="None" ||
            a.Rows[0].P("Presentation").P("Frozen").ValueKind!=JsonValueKind.False ||
            Stamp(m,"CapturedAtUtc") is not {} start || Stamp(n,"CapturedAtUtc") is not {} end || end<=start ||
            m.I("SandboxFrame")<0 || n.I("SandboxFrame")!=w.Frame || m.I("SandboxFrame")>=w.Frame ||
            m.I("SeatObservationSequence")<=0 || n.I("SeatObservationSequence")<=m.I("SeatObservationSequence") ||
            m.I("WorldWidth")!=n.I("WorldWidth") || m.I("WorldHeight")!=n.I("WorldHeight") ||
            m.P("WorldWrap").ValueKind!=n.P("WorldWrap").ValueKind)return null;
        static decimal? Influence(J v){
            var e=v.P("Economy");var value=NativeDecimal(e.P("InfluenceStockRaw"),e.I("FixedPointScale"));
            return value==e.P("InfluenceStockExact").D()?value:null;
        }
        bool Town(J v,out J town,out int people){
            town=default;people=-1;var meta=v.P("Meta");
            if(!meta.B("IsAlive") || meta.P("WorldSeed").ValueKind!=JsonValueKind.Null ||
                meta.S("BridgeVersion")!="0.6.20" || meta.S("GameId")!=proof.S("GameId") || meta.S("LoadId")!=proof.S("LoadId") ||
                !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
                v.List("Settlements").Where(x=>x.P("SettlementGuid").Value()==id).ToArray() is not [var row] ||
                row.S("Status")!="City" || !ExactSite(row,row,meta.I("WorldWidth"),meta.I("WorldHeight")) ||
                row.P("Population").D() is not decimal total || total<0 || total>16777215 || decimal.Truncate(total)!=total ||
                row.At("LiveMeasures.ExactYields.Population").D()!=total || row.P("QueuedPopulation").D()!=0 ||
                row.At("LiveMeasures.QueuedPopulation").D()!=0 || row.At("LiveMeasures.InvestedPopulation").D()!=0)return false;
            town=row;people=(int)total;return true;
        }
        if(!Town(w.Before,out var left,out int from) || !Town(w.After,out var right,out int to) || from-to!=paid ||
            left.I("TileIndex")!=right.I("TileIndex") || PlayerCash(w.Before) is not decimal money ||
            PlayerCash(w.After)!=money || Influence(w.Before) is not decimal influence || Influence(w.After)!=influence ||
            w.Before.P("Economy").I("FixedPointScale")!=w.After.P("Economy").I("FixedPointScale") ||
            right.List("Districts").Where(d=>d.I("TileIndex")==tile).ToArray() is not [var district] ||
            district.S("DistrictType")!="Extension" || district.S("InactiveFlags")!="None" ||
            district.P("ExtractResource").ValueKind!=JsonValueKind.False)return null;
        // Reuse only the visible site checks. No cash order or cash payment
        // is inferred from these two city frames.
        var site=new CashPurchase(id,key,name,true,tile,0,null,money,money,left,right);
        string guid=district.P("DistrictGuid").Value();
        bool retained=!Vacant(site);
        if((retained?!ConvertedPurchase(site,w.Before,w.After):!VisiblePurchase(site,w.After,w.Before)) ||
            w.Before.P("Map").List("ExploredHexTiles").Any(x=>x.P("VisibleDistrictGuid").Value()==guid) ||
            w.After.P("Map").List("ExploredHexTiles").Count(x=>x.P("VisibleDistrictGuid").Value()==guid)!=1)return null;
        return new(id,name,key,tile,guid,retained,paid,from,to,money,influence,left,right);
    }
}
