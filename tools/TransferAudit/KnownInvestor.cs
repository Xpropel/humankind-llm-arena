using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // PlayerScope.InvestorGuard.Observed allows the viewer's own known mine.
    // HasExtractor=false and AlreadyExtracted=false are two projections of the
    // same source. Neither an empty tile nor an old district type is inferred.
    const string OwnDepositKey="PowerInvestor.KnownOwnDepositAfterFog";

    static CampPortion[]? KnownCitySources(J v,InvestorSite site)
    {
        if(v.P("Economy").List("Resources").Where(r=>r.S("Name").Same(site.Ledger) ||
              r.S("MapResourceName").Same(site.Resource)).Take(2).ToArray() is not [var row] ||
           row.P("HaveGodAccess").ValueKind!=JsonValueKind.False)return null;
        var receipt=row.P("Receipt");int total=receipt.I("Cities");
        if(total<=0 || total!=site.Produced || total!=site.Access ||
           new[]{"Outposts","Foreign","Spy","Leech"}.Any(k=>receipt.I(k)!=0) ||
           receipt.P("UnlockedBonusAccess").D()!=0 || receipt.P("GameDifficultyAccess").D()!=0 ||
           !HasRows(receipt,"AccessesFromCities") || !HasRows(receipt,"AccessesFromOutposts") ||
           receipt.List("AccessesFromOutposts").Any())return null;
        var parts=new List<CampPortion>();
        foreach(var source in receipt.List("AccessesFromCities")){
            string owner=source.P("SettlementGuid").Value();
            if(source.P("SettlementGuid").ValueKind!=JsonValueKind.Number || !PositiveId(owner) ||
               source.I("Value")<=0 || source.P("Frozen").ValueKind!=JsonValueKind.False || source.I("LeechedResources")!=0 ||
               v.List("Settlements").Where(z=>z.P("SettlementGuid").Value()==owner).Take(2).ToArray() is not [var town] ||
               town.S("Status")!="City")return null;
            parts.Add(new(owner,source.I("Value")));
        }
        return parts.Sum(p=>(long)p.Value)==total?parts.OrderBy(x=>x.Place,StringComparer.Ordinal).ThenBy(x=>x.Value).ToArray():null;
    }

    static InvestorChange? KnownOwnInvestor(ActionWitness w)
    {
        if(InvestorTool(w)!="use_affinity" || w.Phase!=1 || w.Args.P("x").ValueKind!=JsonValueKind.Number ||
           w.Args.P("y").ValueKind!=JsonValueKind.Number || w.Parameters.ValueKind!=JsonValueKind.Object ||
           w.Parameters.EnumerateObject().Any(p=>p.Value.ValueKind!=JsonValueKind.String) ||
           !Version.TryParse(w.Before.P("Meta").S("BridgeVersion"),out var version) || version<new Version(0,6,20) ||
           ReadInvestorPair(w,true) is not {} change)return null;
        var old=change.Before;var now=change.After;decimal amount=now.Produced-old.Produced;
        if(old.Money!=now.Money || old.Influence-now.Influence!=old.Price ||
           amount is <=0 or >=int.MaxValue || amount!=decimal.Truncate(amount) || amount!=now.Access-old.Access ||
           old.Item!="Extension_Base_"+old.Ledger || old.Home.S("Status")!="City" || old.Home.I("TileIndex")==old.Tile ||
           old.Home.I("MainTerritoryIndex")!=now.Home.I("MainTerritoryIndex") ||
           !Areas(old.Home,"AttachedTerritoryIndices",out var left) || !Areas(now.Home,"AttachedTerritoryIndices",out var right) ||
           !left.SequenceEqual(right) || !left.Contains(old.Territory) || !left.Contains(old.Home.I("MainTerritoryIndex")) ||
           InvestorReadingsText(w,change) is not {Length:>0})return null;
        foreach(bool built in new[]{false,true}){
            var v=built?w.After:w.Before;var site=built?now:old;
            var towns=v.List("Settlements").ToArray();var meter=v.At("EraAndCulture.PowerInvestor");
            if(v.P("Economy").I("FixedPointScale")!=1000 || !Price39(meter,"Stock",out var stock) ||
               !Price39(meter,"Threshold",out var limit) || (built?stock!=0:stock!=limit) ||
               !UniquePositive(towns.Select(t=>t.P("SettlementGuid").Value())) ||
               towns.Any(t=>t.P("SettlementGuid").ValueKind!=JsonValueKind.Number ||
                   t.P("OwnerEmpireIndex").Known() && t.I("OwnerEmpireIndex")!=w.Seat || !HasRows(t,"AttachedTerritoryIndices") ||
                   t.P("SettlementGuid").Value()!=site.Place && (t.I("MainTerritoryIndex")==site.Territory ||
                       t.List("AttachedTerritoryIndices").Any(i=>i.D()==site.Territory))) ||
               v.P("Map").List("ExploredTerritories").Where(t=>t.I("TerritoryIndex")==site.Territory).ToArray() is not [var area] ||
               area.P("IsOwnedByCity").ValueKind!=JsonValueKind.True ||
               area.List("ExploredResourceDeposits").Where(d=>d.I("DepositIndex")==site.Deposit).ToArray() is not [var d] ||
               !d.B("IsStrategic") || d.S("DepositState")!="None" || d.I("ProvidedAccessCount")!=amount ||
               built && !site.Home.List("Districts").Any(z=>z.P("DistrictGuid").Value()==site.District &&
                   z.S("ExtractorResourceName")==site.Ledger))return null;
        }
        if(KnownCitySources(w.Before,old) is not {} before || KnownCitySources(w.After,now) is not {} after ||
           !before.Append(new(old.Place,(int)amount)).OrderBy(x=>x.Place,StringComparer.Ordinal).ThenBy(x=>x.Value).SequenceEqual(after))return null;
        return change;
    }

    // InvestorTarget already proves exact endpoint times, scopes, districts and unchanged
    // existing producers. Require an independent mask and per-city source multiset too.
    static bool KnownDepositNative(ActionWitness w,InvestorChange change,SimulationWitness a,SimulationWitness b)
    {
        foreach(bool built in new[]{false,true}){
            var s=built?b:a;var v=built?w.After:w.Before;var site=built?change.After:change.Before;
            var sim=s.Actual;
            if(sim.I("RegionReadback")!=1 || sim.I("SuspendedIdentityReadback")!=1 ||
               s.Snapshot.I("UnlistedExtractorReadback")!=1 || s.Snapshot.I("SuspendedIdentityReadback")!=1 ||
               KnownCitySources(v,site) is not {} recorded ||
               s.Snapshot.List("Seats").Where(p=>p.I("Seat")==w.Seat).Take(2).ToArray() is not [var player])return false;
            foreach(string channel in new[]{"ExploredMask","VisibleMask"}){
                int tile=site.Tile;
                if(player.P(channel).ValueKind!=JsonValueKind.String || !player.P(channel).TryGetBytesFromBase64(out var bits) ||
                   bits.Length!=((long)s.Width*s.Height+7)/8 || Convert.ToBase64String(bits)!=player.S(channel) ||
                   tile<0 || tile>=(long)s.Width*s.Height ||
                   ((bits[tile>>3]&(1<<(tile&7)))!=0)!=(built || channel=="ExploredMask"))return false;
            }
            var actual=new List<CampPortion>();
            foreach(var town in sim.List("Settlements")){
                string owner=town.P("Id").Value();var land=town.P("Land");
                if(town.P("Id").ValueKind!=JsonValueKind.Number || !land.B("ReverseLinks") ||
                   !Areas(land,"Territories",out var areas) || areas.Contains(site.Territory)!=(owner==site.Place) ||
                   town.P("UnlistedExtractorGuard").Known() || town.List("UnlistedExtractors").Any() ||
                   v.List("Settlements").Where(z=>z.P("SettlementGuid").Value()==owner).ToArray() is not [var publicTown] ||
                   !ExactSite(town,publicTown,s.Width,s.Height) || town.S("Status")!=publicTown.S("Status") ||
                   !Areas(publicTown,"AttachedTerritoryIndices",out var known) || !known.SequenceEqual(areas))return false;
                foreach(var row in town.List("Extractors").Where(x=>x.S("Resource").Same(site.Resource) || x.S("Ledger").Same(site.Ledger))){
                    if(town.S("Status")!="City" || row.S("Resource")!=site.Resource || row.S("Ledger")!=site.Ledger ||
                       row.P("Id").ValueKind!=JsonValueKind.Number || !areas.Contains(row.I("Territory")) ||
                       NativeDecimal(row.P("LocalProduced"),s.Scale) is not decimal n || n is <=0 or >=int.MaxValue ||
                       n!=decimal.Truncate(n) || NativeDecimal(row.P("DepositAmount"),s.Scale)!=n ||
                       row.S("Definition")!=site.Item)return false;
                    actual.Add(new(owner,(int)n));
                }
            }
            if(!actual.OrderBy(p=>p.Place,StringComparer.Ordinal).ThenBy(p=>p.Value).SequenceEqual(recorded))return false;
        }
        return true;
    }
}
