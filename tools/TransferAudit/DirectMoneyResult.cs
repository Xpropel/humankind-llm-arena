using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Processor and player observations bind the district and catalog choice.
    // The separate simulation reader attests the city, cash, influence and queue.
    static TargetAssessment DirectMoneyResult(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows)=>
        ReadCashDistrictNative(w,a,b,rows,null);

    static TargetAssessment ReadCashDistrictNative(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows,
        (Trial Audit,J Pre,J Post)? review)
    {
        if(rows.Where(x=>x.Stage=="GameEffect" && x.Turn==w.T && x.Seat==w.Seat && x.Round==w.Round &&
                x.Frame==w.Frame && x.Key==w.Kind+".DirectMoneySite").ToArray() is not [{Status:"Match"}] ||
           ReadDirectMoney(w) is not {} site || site.Order.Tile is not int tile ||
           !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
           !(Stamp(b.Snapshot,"BeganUtc")>Stamp(w.Before.P("Meta"),"CapturedAtUtc")))return Unread("UnboundCashSitePair");
        var c=site.Order;
        bool pooled=review is {} scope && site.Luxury!=null && scope.Audit.RetainedProjectPair(w,c,a,b,scope.Pre,scope.Post);
        if(review!=null && !pooled)return Unread("IncompleteDirectDistrictReadback");
        bool? Read(SimulationWitness s,J v,J home,decimal money,bool done){
            var q=s.Snapshot;var s0=s.Actual;var meta=v.P("Meta");
            if(q.I("DetailSchema")!=3 || q.I("One")!=s.Scale || q.I("Revision")<0 ||
               q.I("Turn")!=w.T || q.I("Frame")!=s.Frame || q.I("Tiles")!=(long)s.Width*s.Height ||
               q.S("Game")!=meta.S("GameId") || q.S("Load")!=meta.S("LoadId") ||
               meta.I("WorldWidth")!=s.Width || meta.I("WorldHeight")!=s.Height ||
               v.P("Economy").I("FixedPointScale")!=s.Scale ||
               Stamp(q,"BeganUtc") is not {} began || Stamp(q,"Utc") is not {} ended ||
               began>ended || !(ended<=Stamp(meta,"CapturedAtUtc")) ||
               q.I("EconomicReadback")!=1 || s0.I("EconomicReadback")!=1 ||
               q.List("Seats").Where(z=>z.I("Seat")==w.Seat).Take(2).ToArray() is not [var own] ||
               own.P("Simulation").ValueKind!=JsonValueKind.Object || Digest(own.P("Simulation").GetRawText())!=s.NativeSha256 ||
               Digest(s0.GetRawText())!=s.NativeSha256 ||
               s0.List("Settlements").Where(z=>z.P("Id").Value()==c.City).Take(2).ToArray() is not [var city] ||
               NativeDecimal(s0.At("Balances.Money"),s.Scale) is not decimal balance ||
               NativeDecimal(s0.At("Balances.Influence"),s.Scale) is not decimal influence ||
               !HasRows(city.P("Construction"),"Items") || !city.P("Land").B("ReverseLinks"))return null;
            foreach(string channel in new[]{"ExploredMask","VisibleMask"}){
                if(own.P(channel).ValueKind!=JsonValueKind.String || !own.P(channel).TryGetBytesFromBase64(out var mask) ||
                   mask.Length!=((long)s.Width*s.Height+7)/8)return null;
                foreach(int at in new[]{tile,home.I("TileIndex")})
                    if(at<0 || at>=(long)s.Width*s.Height || (mask[at>>3]&(1<<(at&7)))==0)return null;
            }
            int area=v.P("Map").List("ExploredHexTiles").Single(h=>h.I("TileIndex")==tile).I("TerritoryIndex");
            var ledger=city.P("Construction");var line=ledger.List("Items").ToArray();
            var queue=home.List("ConstructionQueue").ToArray();
            if(city.S("Status")!="City" || !ExactSite(city,home,s.Width,s.Height) ||
               city.P("Land").List("Territories").Count(t=>t.D()==area)!=1 ||
               balance!=money || influence!=site.Influence || line.Length!=ledger.I("Count") || line.Length!=queue.Length)return false;
            // Only the independently verified retained participation row has two ledgers.
            int firstSlot=pooled?1:0;
            for(int i=firstSlot;i<line.Length;i++){
                var r=line[i];var u=queue[i];
                if(!IsReadyFlag(r,"Shared") || r.B("Shared") || r.P("Id").ValueKind!=JsonValueKind.Number ||
                   NativeDecimal(r.P("Cost"),s.Scale) is not decimal cost || cost<0 ||
                   NativeDecimal(r.P("Invested"),s.Scale) is not decimal invested || invested<0 ||
                   u.P("ProductionCostExact").D() is not decimal quote || u.P("InvestedProductionExact").D() is not decimal held)return null;
                if(r.P("Id").Value()!=u.P("ConstructionId").Value() || r.S("Definition")!=u.S("DefinitionName") ||
                   !ExactQueueSite(r,u,s.Width,s.Height) || cost!=quote || invested!=held)return false;
            }
            return site.Luxury is {} luxury ? NativeLuxury(s,v,home,city,site,luxury,done) : true;
        }
        var first=Read(a,w.Before,c.First,c.Before,false);
        var last=Read(b,w.After,c.Last,c.After,true);
        if(first==false || last==false)return Observed(false,"NativeDirectDistrictBalancesOrQueue");
        if(first==null || last==null)return Unread("IncompleteDirectDistrictReadback");
        if(pooled)return Observed(true,"NativePaymentLuxuryUpgradeAndRetainedSharedHead");
        if(site.Luxury!=null)return Observed(true,"NativePaymentQueueAndLuxuryExtractorUpgrade");
        return Observed(true,"NativeCityPaymentAndQueueWithDirectDistrictReceipt");
    }
}
