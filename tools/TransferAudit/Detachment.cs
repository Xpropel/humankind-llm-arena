using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Globalization;
using static Source;

internal sealed partial class Trial
{
    sealed record DetachLink(string City,string Camp,int Area,int Main,int CityTile,int CampTile,int[] Old,int[] Now);
    static DetachLink? DetachedLand(ActionWitness w)
    {
        var p=w.Parameters;var arg=w.Args;var ticket=w.Primary;
        var a=w.Before;var b=w.After;var m=a.P("Meta");var n=b.P("Meta");
        string city=p.S("citySettlementGuid");
        int area=arg.I("territoryId"),width=m.I("WorldWidth"),height=m.I("WorldHeight");
        if(w.Kind!="detach_territory_from_city" || w.Order!="OrderDetachTerritoryFromCity" ||
           ticket.S("ActionType")!=w.Kind || ticket.S("OrderType")!=w.Order || !SuccessfulOrder(ticket) ||
           ticket.I("OutcomeKind")!=1 || ticket.S("ActionId")=="" || !UniqueKeys(ticket) ||
           p.ValueKind!=JsonValueKind.Object || arg.ValueKind!=JsonValueKind.Object || !UniqueKeys(p) || !UniqueKeys(arg) ||
           p.EnumerateObject().Count()!=2 || arg.EnumerateObject().Count()!=2 || !PositiveId(city) || arg.S("cityId")!=city ||
           area<0 || p.S("territoryIndex")!=area.ToString(CultureInfo.InvariantCulture) ||
           w.T<1 || w.Seat<0 || w.Round<1 || w.Phase<1 || width<=0 || height<=0 || (long)width*height>1000000 ||
           m.I("SandboxFrame")<0 || n.I("SandboxFrame")!=w.Frame || w.Frame<=m.I("SandboxFrame") ||
           m.I("SeatObservationSequence")<=0 || m.I("SeatObservationSequence")>=n.I("SeatObservationSequence") ||
           Stamp(m,"CapturedAtUtc") is not DateTimeOffset pre || Stamp(n,"CapturedAtUtc") is not DateTimeOffset post || pre>=post ||
           m.S("GameId")=="" || m.S("GameId")!=n.S("GameId") || m.S("LoadId")=="" || m.S("LoadId")!=n.S("LoadId") ||
           m.S("BridgeVersion")!="0.6.20" || n.S("BridgeVersion")!=m.S("BridgeVersion"))return null;
        bool Cell(J cell,int k)=>k>=0 && k<(long)width*height && cell.I("TileIndex")==k && cell.I("Column")==k%width && cell.I("Row")==k/width;
        foreach(var v in new[]{a,b}){
            var meta=v.P("Meta");
            if(meta.I("Turn")!=w.T || meta.I("EmpireIndex")!=w.Seat || !meta.B("IsAlive") || meta.P("WorldSeed").Known() ||
               meta.I("WorldWidth")!=width || meta.I("WorldHeight")!=height || !HasRows(v,"UnavailableSections") ||
               v.List("UnavailableSections").Any() || !HasRows(v,"Settlements") || !v.P("Map").B("HexTilesIncluded") ||
               !UniquePositive(v.List("Settlements").Select(s=>s.P("SettlementGuid").Value())))return null;
            var represented=new HashSet<int>();var centers=new HashSet<int>();
            foreach(var site in v.List("Settlements")){
                int siteTile=site.I("TileIndex");
                if(site.P("SettlementGuid").ValueKind!=JsonValueKind.Number || !Cell(site,siteTile) || !centers.Add(siteTile) ||
                   !Areas(site,"AttachedTerritoryIndices",out var set) || !set.Contains(site.I("MainTerritoryIndex")) ||
                   set.Any(i=>!represented.Add(i)))return null;
            }
            int one=v.P("Economy").I("FixedPointScale");
            foreach(var kind in new[]{"Money","Influence"}){
                var ledger=v.P("Economy");
                if(one<=0 || ledger.P(kind+"StockExact").D() is not decimal full ||
                   NativeDecimal(ledger.P(kind+"StockRaw"),one)!=full)return null;
            }
        }
        if(a.P("Economy").I("FixedPointScale")!=b.P("Economy").I("FixedPointScale"))return null;
        J Site(J v,string id)=>v.List("Settlements").SingleOrDefault(x=>x.P("SettlementGuid").Value()==id);
        var x=Site(a,city);var y=Site(b,city);
        int main=x.I("MainTerritoryIndex"),ct=x.I("TileIndex");
        if(x.S("Status")!="City" || y.S("Status")!="City" || ct!=y.I("TileIndex") || main<0 || main==area ||
           main!=y.I("MainTerritoryIndex") || !Areas(x,"AttachedTerritoryIndices",out var old) ||
           !Areas(y,"AttachedTerritoryIndices",out var now) || !old.Contains(area) || !old.Where(i=>i!=area).SequenceEqual(now) ||
           x.List("DetachOptions").Where(s=>s.I("TerritoryIndex")==area).ToArray() is not [var option] ||
           !option.B("CanDetachNow") || option.S("FailureFlags")!="None" || !HasRows(y,"DetachOptions") ||
           y.List("DetachOptions").Any(s=>s.I("TerritoryIndex")==area) ||
           b.List("Settlements").Where(s=>s.I("MainTerritoryIndex")==area).ToArray() is not [var camp] ||
           camp.S("Status")!="Camp" || !Areas(camp,"AttachedTerritoryIndices",out var territory) ||
           !territory.SequenceEqual([area]))return null;
        string id=camp.P("SettlementGuid").Value();int at=camp.I("TileIndex");
        if(at==ct || a.List("Settlements").Any(t=>t.P("SettlementGuid").Value()==id || t.I("TileIndex")==at) ||
           b.List("Settlements").Count()!=a.List("Settlements").Count()+1)return null;
        foreach(var other in a.List("Settlements").Where(t=>t.P("SettlementGuid").Value()!=city)){
            var next=Site(b,other.P("SettlementGuid").Value());
            if(next.S("Status")!=other.S("Status") || next.I("TileIndex")!=other.I("TileIndex") ||
               next.I("MainTerritoryIndex")!=other.I("MainTerritoryIndex") ||
               !Areas(other,"AttachedTerritoryIndices",out var prior) || !Areas(next,"AttachedTerritoryIndices",out var later) ||
               !prior.SequenceEqual(later))return null;
        }
        var admins=new HashSet<int>();
        foreach(int i in old){
            int admin=-1;
            foreach(var v in new[]{a,b}){
                bool moved=v.Equals(b) && i==area;var map=v.P("Map");
                if(map.List("ExploredTerritories").Where(r=>r.I("TerritoryIndex")==i).ToArray() is not [var r] ||
                   r.I("OwnerEmpireIndex")!=w.Seat || r.P("SettlementGuid").Value()!=(moved?id:city) ||
                   r.I("SettlementCenterTileIndex")!=(moved?at:ct) || r.S("SettlementStatus")!=(moved?"Camp":"City") ||
                   r.P("IsOwnedByCity").ValueKind!=(moved?JsonValueKind.False:JsonValueKind.True))return null;
                int tile=r.I("AdminCenterTileIndex");
                if(i==main && tile!=ct || i==area && tile!=at || admin>=0 && tile!=admin ||
                   map.List("ExploredHexTiles").Where(c=>c.I("TileIndex")==tile).ToArray() is not [var h]||
                   !Cell(h,tile) || h.S("VisibilityState")!="LiveVisible" || h.I("TerritoryIndex")!=i)return null;
                admin=tile;
            }
            if(!admins.Add(admin))return null;
        }
        return new(city,id,area,main,ct,at,old,now);
    }
    static string? DetachLine(ActionWitness w,DetachLink link)
    {
        var home=w.After.List("Settlements").Single(c=>c.P("SettlementGuid").Value()==link.City);
        var jobs=BuyoutJobs(home);var money=w.After.At("Economy.MoneyStockExact").D();
        if(string.IsNullOrEmpty(jobs) || money==null || BuyoutHeadAt(home,money.Value) is not string head)return null;
        static string Amt(J v,string k)=>v.P("Economy").P(k+"StockExact").D()!.Value.ToString("0.0###########################",CultureInfo.InvariantCulture);
        return $"SUCCESS: Territory {link.Area} detached from city {link.City}. New outpostId={link.Camp}. "+
            $"Influence {Amt(w.Before,"Influence")} -> {Amt(w.After,"Influence")}, Money {Amt(w.Before,"Money")} -> {Amt(w.After,"Money")} (all balance changes)."+
            $" Later cityId={link.City} F{w.Frame} | {jobs}{head}.";
    }
    void CheckDetachment(ActionWitness w,J tool)
    {
        var link=DetachedLand(w);var receipt=tool.P("Delivery");
        bool action=link!=null && tool.S("ToolName")=="detach_territory" && tool.B("Succeeded") &&
            tool.I("OrderRows")==1 && tool.I("VerifiedActions")==1 && tool.P("PendingVerification").ValueKind==JsonValueKind.False &&
            tool.I("Round")==w.Round && tool.I("EmpireIndex")==w.Seat && tool.I("Turn")==w.T && receipt.I("Schema")==1 &&
            receipt.I("InputFrame")==w.Before.P("Meta").I("SandboxFrame") && receipt.I("ReturnedFrame")==w.Frame &&
            receipt.I("InputObservation")==w.Before.P("Meta").I("SeatObservationSequence") &&
            receipt.I("ReturnedObservation")==w.After.P("Meta").I("SeatObservationSequence") &&
            Stamp(receipt,"InputCapturedAtUtc")==Stamp(w.Before.P("Meta"),"CapturedAtUtc") &&
            Stamp(receipt,"ReturnedCapturedAtUtc")==Stamp(w.After.P("Meta"),"CapturedAtUtc");
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,w.Kind+".RegionAndOutpost","bound",action?"bound":"",action?"Match":"Unavailable");
        string? expected=action?DetachLine(w,link!):null;
        bool complete=expected!=null && w.Body==expected && receipt.I("BodyChars")==w.Body.Length &&
            receipt.S("BodySha256").Same(Digest(w.Body));
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,w.Kind+".AreaCampBalancesAndQueue","bound",complete?"bound":"",
            w.Delivery??(expected==null?"Unavailable":complete?"Match":"Mismatch"));
    }
    static TargetAssessment DetachedRegion(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] checks)
    {
        var link=DetachedLand(w);
        if(link==null || !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
           checks.Count(c=>c.Stage=="GameEffect"&&c.Turn==w.T&&c.Seat==w.Seat&&c.Round==w.Round&&c.Frame==w.Frame&&
              c.Key==w.Kind+".RegionAndOutpost"&&c.Status=="Match")!=1)return Unread("DetachedScope");
        foreach(var pair in new[]{(a,w.Before),(b,w.After)}){
            var (source,v)=pair;var at=source.Actual;var outer=source.Snapshot;var m=v.P("Meta");
            if(source.Scale!=v.P("Economy").I("FixedPointScale") || source.Width!=m.I("WorldWidth") || source.Height!=m.I("WorldHeight") ||
               outer.I("Frame")!=source.Frame || outer.I("Turn")!=w.T || outer.S("Game")!=m.S("GameId") || outer.S("Load")!=m.S("LoadId") ||
               outer.I("One")!=source.Scale || outer.I("Tiles")!=(long)source.Width*source.Height || outer.I("DetailSchema")!=3 ||
               Stamp(outer,"BeganUtc") is not DateTimeOffset from || Stamp(outer,"Utc") is not DateTimeOffset until || from>until ||
               Stamp(m,"CapturedAtUtc") is not DateTimeOffset capture || until>capture ||
               outer.List("Seats").Where(z=>z.I("Seat")==w.Seat).ToArray() is not [var bound] ||
               !bound.P("Simulation").Known() || !Digest(bound.P("Simulation").GetRawText()).Same(source.NativeSha256) ||
               !Digest(at.GetRawText()).Same(source.NativeSha256) || at.I("RegionReadback")!=1 || at.I("EconomicReadback")!=1 ||
               !HasRows(at,"Settlements") || !UniquePositive(at.List("Settlements").Select(s=>s.P("Id").Value())))
                return Unread("DetachedNativeClockOrRoster");
            var list=at.List("Settlements").ToArray();
            if(list.Length!=v.List("Settlements").Count())return Observed(false,"DetachedRoster");
            foreach(var site in v.List("Settlements")){
                if(list.Where(s=>s.P("Id").Value()==site.P("SettlementGuid").Value()).ToArray() is not [var matched] ||
                   matched.S("Status")!=site.S("Status") || TileOf(matched,source)!=site.I("TileIndex"))
                   return Observed(false,"DetachedLocation");
                if(!matched.P("Land").B("ReverseLinks") || !Areas(matched.P("Land"),"Territories",out var native) ||
                   !Areas(site,"AttachedTerritoryIndices",out var visible))return Unread("DetachedReverseLinks");
                if(!native.SequenceEqual(visible))return Observed(false,"DetachedRegionSplit");
            }
            foreach(var key in new[]{"Money","Influence"}){
                if(NativeDecimal(at.P("Balances").P(key),source.Scale) is not decimal amount)return Unread("DetachedMissingBalance");
                if(v.P("Economy").P(key+"StockExact").D()!=amount)return Observed(false,"DetachedBalances");
            }
        }
        return Observed(true,"DetachedAreaAndNewCamp");
    }
}
