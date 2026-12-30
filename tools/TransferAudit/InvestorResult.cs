using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // No pre-existing facility means no prior native resource counter on that channel.
    // Verify the new site, its current output and both treasuries only.
    static bool SoleListedInvestorFacility(ActionWitness w,SimulationWitness a,SimulationWitness b,InvestorChange c)
    {
        var old=c.Before;var now=c.After;
        if(old.Produced!=0 || old.Access!=0 || now.Access!=now.Produced || now.Produced<=0 ||
            now.Produced!=decimal.Truncate(now.Produced) || now.Produced>int.MaxValue ||
            now.Resource.Length!=10 || !now.Resource.StartsWith("Resource",StringComparison.Ordinal) ||
            !now.Resource[8..].All(char.IsAsciiDigit) || now.Ledger!="Strategic"+now.Resource[8..])return false;

        bool Player(J v,InvestorSite site,bool built){
            var land=v.P("Map").List("ExploredTerritories").Single(x=>x.I("TerritoryIndex")==site.Territory);
            var deposit=land.List("ExploredResourceDeposits").Single(x=>x.I("DepositIndex")==site.Deposit);
            if(deposit.S("DepositState")!="None" || deposit.I("ProvidedAccessCount")!=now.Produced)return false;
            if(v.P("Economy").List("Resources").Where(x=>x.S("Name").Same(site.Ledger) ||
                x.S("MapResourceName").Same(site.Resource)).Take(2).ToArray() is not [var row])return false;
            var r=row.P("Receipt");
            if(row.P("HaveGodAccess").ValueKind!=JsonValueKind.False || r.I("Cities")!=site.Produced ||
               new[]{"Outposts","Foreign","Spy","Leech"}.Any(k=>r.I(k)!=0) ||
               r.P("UnlockedBonusAccess").D()!=0m || r.P("GameDifficultyAccess").D()!=0m ||
               !HasRows(r,"AccessesFromCities") || !HasRows(r,"AccessesFromOutposts") || r.List("AccessesFromOutposts").Any())return false;
            var own=r.List("AccessesFromCities").ToArray();
            return !built ? own.Length==0 : own is [var line] &&
                line.P("SettlementGuid").ValueKind==JsonValueKind.Number && line.P("SettlementGuid").Value()==site.Place && line.I("Value")==site.Produced &&
                line.P("Frozen").ValueKind==JsonValueKind.False && line.I("LeechedResources")==0;
        }
        if(!Player(w.Before,old,false) || !Player(w.After,now,true))return false;
        static bool Id(J x)=>x.P("Id").ValueKind==JsonValueKind.Number && x.P("Id").TryGetUInt64(out var id) && id>0;
        bool Complete(SimulationWitness s,InvestorSite site){
            var z=s.Actual;
            if(s.Snapshot.I("UnlistedExtractorReadback")!=1 || s.Snapshot.I("SuspendedIdentityReadback")!=1 ||
               z.I("SuspendedIdentityReadback")!=1 || z.I("RegionReadback")!=1 ||
               z.I("BuyerReadback")!=1 || !HasRows(z,"BuyerLedger") || z.List("BuyerLedger").Any() ||
               !HasRows(z,"TradeOperations") || z.List("TradeOperations").Any())return false;
            foreach(var town in z.List("Settlements")){
                if(!Id(town) || town.List("UnlistedExtractors").Any() || town.P("UnlistedExtractorGuard").Known() ||
                   town.List("Extractors").Any(x=>!Id(x) || x.P("Listed").Known() && !x.B("Listed") ||
                     x.S("Ledger").Same(site.Ledger) && x.S("Ledger")!=site.Ledger ||
                     x.S("Resource").Same(site.Resource) && x.S("Resource")!=site.Resource))return false;
                if(town.P("Id").Value()==site.Place){
                    if(!town.P("Land").B("ReverseLinks") || !Areas(town.P("Land"),"Territories",out var ids) ||
                        !ids.Contains(site.Territory))return false;
                }else if(town.P("Land").List("Territories").Any(i=>i.D()==site.Territory))return false;
            }
            return true;
        }
        if(!Complete(a,old) || !Complete(b,now))return false;
        var towns=b.Actual.List("Settlements").ToDictionary(x=>x.P("Id").Value());
        foreach(var town in a.Actual.List("Settlements")){
            string owner=town.P("Id").Value();
            if(!towns.TryGetValue(owner,out var after) || town.S("Status")=="" || after.S("Status")!=town.S("Status") ||
                town.I("Column")!=after.I("Column") || town.I("Row")!=after.I("Row"))return false;
            var before=town.List("Extractors").ToDictionary(x=>x.P("Id").Value());
            foreach(var facility in after.List("Extractors")){
                string id=facility.P("Id").Value();
                if(owner==now.Place && id==now.District)continue; // exact target fully checked by Verify
                if(!before.Remove(id,out var prior) || !SameData(prior,facility))return false;
            }
            if(before.Count!=0)return false;
        }
        return true;
    }

    // A receipt or a money delta alone never proves the site. Require the
    // independent observer's own settlement, exact location and new district.
    TargetAssessment InvestorTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] checks){
        if(checks.Where(c=>c.Stage=="GameEffect").ToArray() is not [var paired] ||
            paired.Key is not ("PowerInvestor.OwnBuild" or OwnDepositKey) || paired.Status!="Match" || paired.Turn!=w.T ||
            paired.Seat!=w.Seat || paired.Round!=w.Round || paired.Frame!=w.Frame ||
            (paired.Key==OwnDepositKey?KnownOwnInvestor(w):ReadInvestor(w)) is not {} change)
            return Unread("UnboundPowerInvestor");
        var old=change.Before;var now=change.After;
        bool Bound(SimulationWitness s,J v){
            var m=v.P("Meta");var sample=s.Snapshot;var sim=s.Actual;
            int revision=sample.I("Revision");
            if(!revisions.TryGetValue((w.T,s.Frame),out var group) || revision<0 || revision>=group.Count ||
                RevisionFor(group,Stamp(m,"CapturedAtUtc"))!=revision || group[revision].GetRawText()!=sample.GetRawText())return false;
            return s.Width==m.I("WorldWidth") && s.Height==m.I("WorldHeight") && s.Scale==v.P("Economy").I("FixedPointScale") &&
                sample.I("One")==s.Scale && sample.I("Tiles")==(long)s.Width*s.Height && sample.I("DetailSchema")==3 &&
                sample.I("Turn")==w.T && sample.I("Frame")==s.Frame && sample.S("Game")==m.S("GameId") &&
                sample.S("Load")==m.S("LoadId") && Stamp(sample,"BeganUtc") is {} start && Stamp(sample,"Utc") is {} end &&
                start<=end && end<=Stamp(m,"CapturedAtUtc") && sample.I("EconomicReadback")==1 && sim.I("EconomicReadback")==1 &&
                sample.I("ExtractorReadback")==1 && sim.I("ExtractorReadback")==1 && sim.I("UnlistedExtractorReadback")==1 &&
                sample.List("Seats").Where(x=>x.I("Seat")==w.Seat).Take(2).ToArray() is [var self] && self.B("IsAlive") &&
                self.P("Simulation").ValueKind==JsonValueKind.Object && Digest(self.P("Simulation").GetRawText())==s.NativeSha256 &&
                Digest(sim.GetRawText())==s.NativeSha256 && UniqueKeys(sim);
        }
        if(!WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
            !Bound(a,w.Before) || !Bound(b,w.After) || !(Stamp(w.Before.P("Meta"),"CapturedAtUtc")<Stamp(b.Snapshot,"BeganUtc")))
            return Unread("NoAsOfInvestorSitePair");
        if(old.Money!=now.Money || old.Influence-now.Influence!=old.Price ||
            now.Produced<=old.Produced || now.Produced-old.Produced!=now.Access-old.Access)
            return new("ContextOnly","InvestorOtherNetChanges");

        // Numeric disagreement is reserved for comparable readings. An absent,
        // suspended or ambiguous listing cannot be recast as a different value.
        bool? Verify(SimulationWitness s,J v,InvestorSite site,bool built,out Dictionary<string,decimal> sources){
            sources=new(StringComparer.Ordinal);
            var z=s.Actual;var towns=z.List("Settlements").ToArray();
            if(!HasRows(z,"Settlements") || !UniquePositive(towns.Select(t=>t.P("Id").Value())) ||
                !towns.Select(t=>t.P("Id").Value()).Order().SequenceEqual(v.List("Settlements").Select(t=>t.P("SettlementGuid").Value()).Order()) ||
                towns.Any(t=>!DistinctFacilities(t,s.Width,s.Height) || !HasRows(t,"UnlistedExtractors") ||
                    t.P("SuspendedExtractorIdentity").Known()) ||
                towns.Where(t=>t.P("Id").Value()==site.Place).ToArray() is not [var home] ||
                home.S("Status")!=site.Home.S("Status") || !ExactSite(home,site.Home,s.Width,s.Height) ||
                NativeDecimal(z.At("Balances.Money"),s.Scale) is not decimal money ||
                NativeDecimal(z.At("Balances.Influence"),s.Scale) is not decimal influence)return null;
            bool Here(J d)=>d.P("Id").Value()==now.District || TileOf(d,s)==site.Tile;
            bool Related(J d)=>d.S("Ledger")==site.Ledger || d.S("Resource")==site.Resource;
            if(towns.SelectMany(t=>t.List("UnlistedExtractors")).Any(d=>Here(d) || Related(d)))return null;
            var all=towns.SelectMany(t=>t.List("Extractors")).ToArray();
            bool comparable=true;
            if(!UniquePositive(all.Select(d=>d.P("Id").Value())) || all.Any(d=>Here(d) && !Related(d)) ||
                all.Select(d=>TileOf(d,s)).Distinct().Count()!=all.Length || all.Count(Here)!=(built?1:0))return null;
            foreach(var town in towns)foreach(var d in town.List("Extractors").Where(Related)){
                if(d.S("Ledger")!=site.Ledger || d.S("Resource")!=site.Resource || d.S("Inactive")!="None" ||
                    d.P("Listed").Known() && !d.B("Listed") ||
                    NativeDecimal(d.P("LocalProduced"),s.Scale) is not decimal local || local<=0 ||
                    NativeDecimal(d.P("Produced"),s.Scale) is not decimal produced || produced<0 ||
                    NativeDecimal(d.P("Access"),s.Scale) is not decimal access || access<0)return null;
                if(Here(d)){
                    if(!built || town.P("Id").Value()!=site.Place || d.P("Id").Value()!=site.District ||
                        TileOf(d,s)!=site.Tile || d.I("Territory")!=site.Territory || d.S("Definition")!=site.Item ||
                        NativeDecimal(d.P("DepositAmount"),s.Scale) is not decimal amount || amount<=0 ||
                        amount!=local || local!=now.Produced-old.Produced)return null;
                }
                string key=string.Join("/",town.P("Id").Value(),d.P("Id").Value(),TileOf(d,s),d.I("Territory"),d.S("Definition"));
                if(!sources.TryAdd(key,local))return null;
                if(produced!=site.Produced || access!=site.Access)comparable=false;
            }
            return comparable && money==site.Money && influence==site.Influence;
        }
        var left=Verify(a,w.Before,old,false,out var first);
        var right=Verify(b,w.After,now,true,out var last);
        if(left==null || right==null)return Unread("IncompletePowerInvestorSite");
        if(paired.Key==OwnDepositKey && (first.Count==0 || !KnownDepositNative(w,change,a,b)))
            return Unread("UnboundOwnDepositNative");
        bool camp=old.Home.S("Status")=="Camp";
        if(camp && (first.Count==0 || !InvestorCampSources(w,change,a,b)))
            return Unread("UnboundCampInvestorSources");
        if(first.Count==0){
            if(last.Count!=1 || last.Values.Single()!=now.Produced || !SoleListedInvestorFacility(w,a,b,change))
                return Unread("NoUniquePowerInvestorAddition");
            if(!left.Value || !right.Value)return Observed(false,"PowerInvestorBalancesOrLedger");
            return Observed(true,"OwnSoleListedExtractorSiteAndNativeBalances");
        }
        if(last.Count!=first.Count+1 || first.Any(k=>!last.TryGetValue(k.Key,out var n) || n!=k.Value) ||
            first.Values.Sum()!=old.Produced || last.Values.Sum()!=now.Produced)return Unread("NoUniquePowerInvestorAddition");
        if(!left.Value || !right.Value)return Observed(false,"PowerInvestorBalancesOrLedger");
        if(paired.Key==OwnDepositKey)return Observed(true,"OwnListedExtractorAfterFogAndNativeBalances");
        if(CampFirstListing(change))return Observed(true,"OwnCampAdditionalListedExtractorAndNativeBalances");
        return Observed(true,camp?"OwnCampListedExtractorAndNativeBalances":"OwnNewExtractorAndNativeBalances");
    }
}
