using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The caller resolves only AsOf samples by the two exact action view hashes.
    // Here, recheck the native clock, direct payload, and both visibility masks.
    static TargetAssessment ReviewedExtractorResult(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] log){
        if(log.Where(x=>x.Stage=="GameEffect").ToArray() is not [var hit] || hit.Key!=CityExtractorKey ||
           hit.Status!="Match" || hit.Turn!=w.T || hit.Seat!=w.Seat || hit.Frame!=w.Frame || hit.Round!=w.Round ||
           ReviewedCitySite(w) is not {} c)return Unread("NoBoundExtractor");
        return ExtractorSetFailure(w,a,b,c) ?? ConfirmExtractor(a,b,c,w.Before,w.After);
    }

    // Shared clock, visibility, funds and empire-wide delta. A null result only
    // permits further checks. It never establishes the selected site on its own.
    static TargetAssessment? ExtractorSetFailure(ActionWitness w,SimulationWitness a,SimulationWitness b,AppliedSite c){
        bool Bound(SimulationWitness s,J view){
            var row=s.Snapshot;var m=view.P("Meta");var z=s.Actual;
            if(row.S("Game")!=m.S("GameId") || row.S("Load")!=m.S("LoadId") || row.I("Revision")<0 ||
               row.I("Turn")!=w.T || row.I("Frame")!=s.Frame || s.Width!=m.I("WorldWidth") || s.Height!=m.I("WorldHeight") ||
               row.I("Tiles")!=(long)s.Width*s.Height || s.Scale!=row.I("One") || s.Scale!=view.At("Economy.FixedPointScale").D() ||
               Stamp(row,"BeganUtc") is not {} start || Stamp(row,"Utc") is not {} end ||
               start>end || !(end<=Stamp(m,"CapturedAtUtc")) || ExtractorSchema(row)!=1 ||
               z.I("EconomicReadback")!=1 || z.I("ExtractorReadback")!=1 ||
               z.I("UnlistedExtractorReadback")!=1 || row.I("UnlistedExtractorReadback")!=1 ||
               row.List("Seats").Where(x=>x.I("Seat")==w.Seat).ToArray() is not [var own] ||
               !own.B("IsAlive") || !UniqueKeys(own) || own.P("Simulation").ValueKind!=JsonValueKind.Object ||
               Digest(own.P("Simulation").GetRawText())!=s.NativeSha256 || Digest(z.GetRawText())!=s.NativeSha256)return false;
            foreach(string key in new[]{"VisibleMask","ExploredMask"}){
                if(own.P(key).ValueKind!=JsonValueKind.String || !own.P(key).TryGetBytesFromBase64(out var mask) ||
                   mask.Length!=((long)s.Width*s.Height+7)/8)return false;
                foreach(int tile in new[]{c.Tile,c.Initial.Home.I("TileIndex")})
                    if((mask[tile>>3]&(1<<(tile&7)))==0)return false;
            }
            return true;
        }
        if(!WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
           !Bound(a,w.Before) || !Bound(b,w.After) || !(Stamp(w.Before.P("Meta"),"CapturedAtUtc")<Stamp(b.Snapshot,"BeganUtc")))
            return Unread("NoAsOfReviewedExtractorPair");

        // Require an existing native reading for this resource and isolate the one
        // new source. A repeated empire total on several rows is never added up.
        bool? Read(SimulationWitness s,J v,ResourceSite site,bool built,out Dictionary<string,decimal> sources){
            sources=new(StringComparer.Ordinal);
            var z=s.Actual;var towns=z.List("Settlements").ToArray();
            string raw=site.Deposit.S("ResourceName");
            if(!UniquePositive(towns.Select(t=>t.P("Id").Value())) ||
               !towns.Select(t=>t.P("Id").Value()).Order().SequenceEqual(v.List("Settlements").Select(t=>t.P("SettlementGuid").Value()).Order()) ||
               towns.Any(t=>!DistinctFacilities(t,s.Width,s.Height) || !HasRows(t,"UnlistedExtractors") ||
                   t.P("UnlistedExtractorGuard").Known() || t.P("SuspendedExtractorIdentity").Known()) ||
               towns.Where(t=>t.P("Id").Value()==c.Place).ToArray() is not [var home] ||
               home.S("Status")!="City" || !ExactSite(home,site.Home,s.Width,s.Height) ||
               NativeDecimal(z.At("Balances.Money"),s.Scale) is not decimal money ||
               NativeDecimal(z.At("Balances.Influence"),s.Scale) is not decimal influence)return null;
            bool SameSite(J d)=>d.P("Id").Value()==c.Last.Facility || TileOf(d,s)==c.Tile;
            bool Related(J d)=>d.S("Ledger").Same(c.Resource) || d.S("Resource").Same(raw);
            if(towns.SelectMany(t=>t.List("UnlistedExtractors")).Any(d=>SameSite(d) || Related(d)))return null;
            var all=towns.SelectMany(t=>t.List("Extractors")).ToArray();
            if(!UniquePositive(all.Select(d=>d.P("Id").Value())) || all.Count(SameSite)!=(built?1:0) ||
               all.Any(d=>SameSite(d) && !Related(d)) || all.Select(d=>TileOf(d,s)).Distinct().Count()!=all.Length)return null;
            bool match=money==site.Money && influence==site.Influence;
            foreach(var town in towns)foreach(var d in town.List("Extractors").Where(Related)){
                if(d.S("Ledger")!=c.Resource || d.S("Resource")!=raw || d.S("Inactive")!="None" ||
                   d.P("Listed").Known() && !d.B("Listed") ||
                   NativeDecimal(d.P("Produced"),s.Scale) is not decimal own || own<0 ||
                   NativeDecimal(d.P("Access"),s.Scale) is not decimal total || total<0 ||
                   NativeDecimal(d.P("DepositAmount"),s.Scale) is not decimal amount || amount<=0 ||
                   NativeDecimal(d.P("LocalProduced"),s.Scale) is not decimal local || local<=0)return null;
                if(SameSite(d) && (!built || town.P("Id").Value()!=c.Place || d.P("Id").Value()!=c.Last.Facility ||
                   TileOf(d,s)!=c.Tile || d.I("Territory")!=site.Deposit.I("TerritoryIndex") || d.S("Definition")!=c.Item ||
                   amount!=local || local!=c.Last.Own-c.Initial.Own))return null;
                string id=string.Join("/",town.P("Id").Value(),d.P("Id").Value(),TileOf(d,s),d.I("Territory"),d.S("Definition"),Number(amount));
                if(!sources.TryAdd(id,local))return null;
                match&=own==site.Own && total==site.Total;
            }
            return match;
        }
        var left=Read(a,w.Before,c.Initial,false,out var first);var right=Read(b,w.After,c.Last,true,out var last);
        if(left==null || right==null || first.Count==0 || last.Count!=first.Count+1 ||
           first.Any(x=>!last.TryGetValue(x.Key,out var y) || y!=x.Value) ||
           first.Values.Sum()!=c.Initial.Own || last.Values.Sum()!=c.Last.Own)return Unread("NoUniqueReviewedExtractorAddition");
        if(!left.Value || !right.Value)return Observed(false,"ExtractorSettlementOrFundsOrLedger");
        return null;
    }
}
