using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A camp may replace a non-extracting Exploitation row in place. Only the
    // player's existing district roster supplies the old ID. The map carries no
    // visible district ID before this transition. Never call this a new district.
    sealed record CampPortion(string Place,int Value);
    static CampPortion[]? InvestorCampParts(J v,InvestorSite site,bool built,int amount)
    {
        if(v.P("Economy").List("Resources").Where(r=>r.S("Name").Same(site.Ledger) ||
            r.S("MapResourceName").Same(site.Resource)).Take(2).ToArray() is not [var resource] ||
            resource.S("Name")!=site.Ledger || resource.S("MapResourceName")!=site.Resource ||
            resource.P("HaveGodAccess").ValueKind!=JsonValueKind.False)return null;
        var r=resource.P("Receipt");
        int cities=r.I("Cities"),posts=r.I("Outposts");
        if(cities<=0 || posts!=(built?amount:0) || (long)cities+posts!=site.Produced || site.Access!=site.Produced ||
           new[]{"Foreign","Spy","Leech"}.Any(k=>r.I(k)!=0) || r.P("UnlockedBonusAccess").D()!=0 ||
           r.P("GameDifficultyAccess").D()!=0 || !HasRows(r,"AccessesFromCities") ||
           !HasRows(r,"AccessesFromOutposts"))return null;
        bool Entry(J line,out string place){
            place=line.P("SettlementGuid").Value();
            return line.P("SettlementGuid").ValueKind==JsonValueKind.Number && PositiveId(place) &&
                line.I("Value")>0 && line.P("Frozen").ValueKind==JsonValueKind.False && line.I("LeechedResources")==0;
        }
        var portions=new List<CampPortion>();
        foreach(var line in r.List("AccessesFromCities")){
            if(!Entry(line,out string place) || site.Place==place ||
                v.List("Settlements").Where(t=>t.P("SettlementGuid").Value()==place).Take(2).ToArray()
                    is not [var city] || city.S("Status")!="City")return null;
            portions.Add(new(place,line.I("Value")));
        }
        var outposts=r.List("AccessesFromOutposts").ToArray();
        if(portions.Sum(p=>(long)p.Value)!=cities || (!built?outposts.Length!=0:
            outposts is not [var added] || !Entry(added,out string home) || home!=site.Place ||
            added.I("Value")!=amount))return null;
        // Two different extractors in one city may legitimately have the same
        // settlement and contribution. Preserve every occurrence, including ties.
        return portions.OrderBy(p=>p.Place,StringComparer.Ordinal).ThenBy(p=>p.Value).ToArray();
    }

    static bool InvestorCampPair(ActionWitness w,InvestorSite old,InvestorSite now)
    {
        decimal delta=now.Produced-old.Produced;
        if(old.Home.S("Status")!="Camp" || now.Home.S("Status")!="Camp" || old.District!="" ||
            !PositiveId(now.District) || old.Money!=now.Money || old.Influence-now.Influence!=old.Price ||
            delta is <=0 or >int.MaxValue || delta!=decimal.Truncate(delta) || now.Access-old.Access!=delta ||
            old.Resource.Length!=10 || !old.Resource.StartsWith("Resource",StringComparison.Ordinal) ||
            !old.Resource[8..].All(char.IsAsciiDigit) || old.Ledger!="Strategic"+old.Resource[8..] ||
            !Price39(w.Before.At("EraAndCulture.PowerInvestor"),"Stock",out var meter) ||
            meter!=w.Before.At("EraAndCulture.PowerInvestor.ThresholdExact").D())return false;
        foreach(bool built in new[]{false,true}){
            var s=built?now:old;var view=built?w.After:w.Before;var home=s.Home;
            var land=view.P("Map").List("ExploredTerritories").Where(x=>x.I("TerritoryIndex")==s.Territory).ToArray();
            if(land is not [var area] || area.P("IsOwnedByCity").ValueKind!=JsonValueKind.False ||
                area.S("SettlementStatus")!="Camp" || area.I("OwnerEmpireIndex")!=w.Seat ||
                area.P("SettlementGuid").Value()!=s.Place || home.I("MainTerritoryIndex")!=s.Territory ||
                !Areas(home,"AttachedTerritoryIndices",out var regions) || !regions.Contains(s.Territory) ||
                area.List("ExploredResourceDeposits").Where(x=>x.I("DepositIndex")==s.Deposit).Take(2).ToArray() is not [var d] ||
                !d.B("IsStrategic") || d.S("DepositState")!="None" || d.I("ProvidedAccessCount")!=delta ||
                view.List("Settlements").Where(z=>z.P("SettlementGuid").Value()!=s.Place)
                    .Any(z=>z.List("AttachedTerritoryIndices").Any(i=>i.D()==s.Territory)))return false;
            bool Here(J x)=>x.P("DistrictGuid").Value()==now.District || x.I("TileIndex")==s.Tile ||
                x.I("Column")==s.X && x.I("Row")==s.Y;
            if(!built && !home.List("Districts").Any(Here)){
                if(!CampListingPair(w,old,now))return false;
                continue;
            }
            if(view.List("Settlements").SelectMany(t=>t.List("Districts")).Count(Here)!=1 ||
                home.List("Districts").Where(Here).ToArray() is not [var slot] ||
                slot.P("DistrictGuid").ValueKind!=JsonValueKind.Number || slot.P("DistrictGuid").Value()!=now.District ||
                slot.I("TileIndex")!=s.Tile || slot.I("Column")!=s.X || slot.I("Row")!=s.Y ||
                slot.S("InactiveFlags")!="None" || slot.B("IsOwnedByCity"))return false;
            if(!built){
                if(slot.S("DefinitionName")!="Exploitation" || slot.P("ExtractResource").ValueKind!=JsonValueKind.Null ||
                    slot.P("ExtractorResourceName").ValueKind!=JsonValueKind.Null)return false;
            }else if(!slot.B("ExtractResource") || slot.S("DefinitionName")!=s.Item ||
                slot.S("ExtractorResourceName")!=s.Ledger || s.Item=="Exploitation")return false;
        }
        return InvestorCampParts(w.Before,old,false,(int)delta) is {Length:>0} prior &&
            InvestorCampParts(w.After,now,true,(int)delta) is {} current && prior.SequenceEqual(current);
    }

    // Called after InvestorTarget has bound both timed samples, compared the
    // global ledger on every relevant source, and checked all existing identities.
    // The original extractor was absent from the native pre-roster. The old
    // Exploitation identity is a player fact, not an independent native reading.
    static bool InvestorCampSources(ActionWitness w,InvestorChange c,SimulationWitness a,SimulationWitness b)
    {
        int amount=(int)(c.After.Produced-c.Before.Produced);
        foreach(bool built in new[]{false,true}){
            var sample=built?b:a;var site=built?c.After:c.Before;var v=built?w.After:w.Before;
            var native=sample.Actual;var towns=native.List("Settlements").ToArray();
            if(native.I("RegionReadback")!=1 || native.I("SuspendedIdentityReadback")!=1 ||
               sample.Snapshot.I("UnlistedExtractorReadback")!=1 || sample.Snapshot.I("SuspendedIdentityReadback")!=1 ||
               InvestorCampParts(v,site,built,amount) is not {} recorded)return false;
            var pieces=new List<CampPortion>();
            foreach(var town in towns){
                string key=town.P("Id").Value();var land=town.P("Land");
                if(town.P("Id").ValueKind!=JsonValueKind.Number || !land.B("ReverseLinks") ||
                    !Areas(land,"Territories",out var areas) || areas.Contains(site.Territory)!=(key==site.Place) ||
                    town.P("UnlistedExtractorGuard").Known() || town.List("UnlistedExtractors").Any() ||
                    v.List("Settlements").Where(t=>t.P("SettlementGuid").Value()==key).ToArray() is not [var townView] ||
                    AlignFacility(town,townView,v.P("Economy"),sample.Width,sample.Height,sample.Scale)!="Match")return false;
                var sites=town.List("Extractors").ToArray();
                if(key==site.Place){
                    if(town.S("Status")!="Camp" || (!built?sites.Length!=0:sites is not [var only] ||
                        only.P("Id").Value()!=site.District || only.P("Id").ValueKind!=JsonValueKind.Number ||
                        TileOf(only,sample)!=site.Tile || NativeDecimal(only.P("LocalProduced"),sample.Scale)!=amount ||
                        NativeDecimal(only.P("DepositAmount"),sample.Scale)!=amount))return false;
                    continue;
                }
                foreach(var row in sites.Where(x=>x.S("Resource").Same(site.Resource) || x.S("Ledger").Same(site.Ledger))){
                    if(town.S("Status")!="City" || row.S("Resource")!=site.Resource || row.S("Ledger")!=site.Ledger ||
                        row.P("Id").ValueKind!=JsonValueKind.Number || !areas.Contains(row.I("Territory")) ||
                        NativeDecimal(row.P("LocalProduced"),sample.Scale) is not decimal n || n<=0 ||
                        n>int.MaxValue || n!=decimal.Truncate(n))return false;
                    pieces.Add(new(key,(int)n));
                }
            }
            if(!pieces.OrderBy(x=>x.Place,StringComparer.Ordinal).ThenBy(x=>x.Value).SequenceEqual(recorded))return false;
        }
        return true;
    }
}
