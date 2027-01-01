using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static int ExtractorSchema(J r)
    {
        bool tagged=r.P("ExtractorReadback").ValueKind!=JsonValueKind.Undefined;
        if(tagged && (r.I("ExtractorReadback")!=1 || EconomyVersion(r)!=1))return -1;
        foreach(var seat in r.List("Seats")){
            var sim=seat.P("Simulation");
            if(!sim.Known())continue;
            if(tagged ? sim.I("ExtractorReadback")!=1 : sim.P("ExtractorReadback").ValueKind!=JsonValueKind.Undefined)return -1;
            if(!tagged && sim.List("Settlements").Any(x=>x.P("Extractors").ValueKind!=JsonValueKind.Undefined))return -1;
        }
        return tagged?1:0;
    }

    static bool DistinctFacilities(J town,int width,int height)
    {
        if(!HasRows(town,"Extractors") || width<1 || height<1)return false;
        var rows=town.List("Extractors").ToArray();
        return rows.Length<=10000 && rows.All(d=>PositiveId(d.P("Id").Value()) && d.I("Column")>=0 &&
            d.I("Column")<width && d.I("Row")>=0 && d.I("Row")<height && d.I("Territory")>=0 &&
            MemoryName(d.S("Definition")) && MemoryName(d.S("Ledger")) && MemoryName(d.S("Resource")) && d.S("Inactive")!="") &&
            rows.Select(d=>d.P("Id").Value()).Distinct().Count()==rows.Length &&
            rows.Select(d=>(d.I("Column"),d.I("Row"))).Distinct().Count()==rows.Length;
    }

    static string AlignFacility(J raw,J shown,J economy,int width,int height,int scale,J view=default,HashSet<string>? verifiedSuspended=null)
    {
        if(!DistinctFacilities(raw,width,height) || !HasRows(shown,"Districts"))return "Unavailable";
        var rows=raw.List("Extractors").ToArray();
        var displayed=shown.List("Districts").Where(d=>d.B("ExtractResource") &&
            (verifiedSuspended==null || !(d.S("InactiveFlags")=="CityBesieged" && verifiedSuspended.Contains(d.P("DistrictGuid").Value())))).ToArray();
        if(raw.P("Id").Value()!=shown.P("SettlementGuid").Value() || !PositiveId(raw.P("Id").Value()) ||
            raw.S("Status")!=shown.S("Status") || !ExactSite(raw,shown,width,height) ||
            !rows.Select(x=>x.P("Id").Value()).Order().SequenceEqual(displayed.Select(x=>x.P("DistrictGuid").Value()).Order()))
            return "Mismatch";
        foreach(var d in rows){
            var id=d.P("Id").Value();
            if(shown.List("Districts").Where(z=>z.P("DistrictGuid").Value()==id).ToArray() is not [var card] ||
                !ExactSite(d,card,width,height) || card.S("DefinitionName")!=d.S("Definition") ||
                card.S("InactiveFlags")!=d.S("Inactive") || !card.B("ExtractResource"))return "Mismatch";
            if(!HasRows(economy,"Resources") || !HasRows(shown,"DepositDevelopmentOptions") ||
                NativeDecimal(d.P("Produced"),scale) is not decimal prod || NativeDecimal(d.P("Access"),scale) is not decimal total ||
                prod<0 || total<0 || NativeDecimal(d.P("LocalProduced"),scale)==null ||
                NativeDecimal(d.P("DepositAmount"),scale)==null)return "Unavailable";
            var candidates=shown.List("DepositDevelopmentOptions").Where(u=>u.I("TileIndex")==card.I("TileIndex")).ToArray();
            if(candidates.Length==0)return "Missing";
            if(candidates is not [var one] || !one.B("AlreadyExtracted") || one.I("TerritoryIndex")!=d.I("Territory") ||
                !ExactSite(d,one,width,height) || one.S("ResourceName")!=d.S("Resource") || one.S("NormalizedResourceId")!=d.S("Ledger") ||
                one.S("ExtractorDefinitionName")!=d.S("Definition") && !ActualLuxury(view,shown,d,card,one,width,height))return "Mismatch";
            var ledger=economy.List("Resources").Where(x=>x.S("Name")==d.S("Ledger") || x.S("MapResourceName")==d.S("Resource")).ToArray();
            if(ledger.Length==0)return "Missing";
            if(ledger is not [var named] || named.S("Name")!=d.S("Ledger") || named.S("MapResourceName")!=d.S("Resource") ||
                named.P("ProducedAccessCount").D()!=prod || named.P("TotalAccessCountExact").D()!=total)return "Mismatch";
        }
        return "Match";
    }

    void CompareFacilities(J view,J actual,int t,int seat,int frame,int scale,bool first,bool current,bool identityChannel=false)
    {
        string group=first?"SimulationExtractors":"SimulationExtractorsRepeat";
        void Mark(string key,string status)=>CheckValue(group,t,seat,0,frame,key,"bound",status=="Match"?"bound":"",status);
        if(!current || actual.I("Seat")!=seat || !PublishedAt(actual.I("Frame"),frame) ||
            view.At("Meta.SandboxFrame").D()!=frame || view.At("Meta.Turn").D()!=t || view.At("Meta.EmpireIndex").D()!=seat)
            {Mark("Clock","OffClock");return;}
        if(actual.I("ExtractorReadback")!=1 || !HasRows(actual,"Settlements") || !HasRows(view,"Settlements"))
            {Mark("Sites","Unavailable");return;}
        var cities=actual.List("Settlements").ToArray();
        if(!cities.Select(c=>c.P("Id").Value()).Order().SequenceEqual(view.List("Settlements").Select(c=>c.P("SettlementGuid").Value()).Order()))
            {Mark("Sites","Mismatch");return;}
        int width=view.P("Meta").I("WorldWidth"),height=view.P("Meta").I("WorldHeight");
        foreach(var town in cities){
            string id=town.P("Id").Value();
            var own=view.List("Settlements").Where(x=>x.P("SettlementGuid").Value()==id).ToArray();
            if(own is not [var city]){Mark("Sites","Ambiguous");continue;}
            HashSet<string>? verifiedSuspended=null;
            if(town.P("SuspendedExtractorIdentity").Known()){
                string result=identityChannel && actual.I("SuspendedIdentityReadback")==1 &&
                    actual.I("UnlistedExtractorReadback")==1 && cities.Count(z=>z.P("Id").Value()==id)==1
                    ?SuspendedObservation(town,city,view,seat,width,height,frame,actual.I("Frame")):"Unavailable";
                CheckValue(first?"SuspendedIdentity":"SuspendedIdentityRepeat",t,seat,0,frame,id+".InactiveOnly",
                    "bound",result=="Match"?"bound":"",result);
                if(result=="Match")
                    verifiedSuspended=town.List("SuspendedExtractorIdentity")
                        .Where(d=>d.P("Listed").ValueKind==JsonValueKind.False && d.S("Inactive")=="CityBesieged")
                        .Select(d=>d.P("Id").Value())
                        .ToHashSet(StringComparer.Ordinal);
            }
            if(actual.I("UnlistedExtractorReadback")==1){
                string domain=FacilityDomain(town,city,view,seat,width,height,scale);
                if(domain!="NoUnlisted")CheckValue(first?"ExtractorDomain":"ExtractorDomainRepeat",t,seat,0,frame,
                    id+".ListedAndUnlisted","bound",domain=="Match"?"bound":"",domain);
            }
            string status=AlignFacility(town,city,view.P("Economy"),width,height,scale,verifiedSuspended:verifiedSuspended);
            if(status=="Mismatch" && AlignFacility(town,city,view.P("Economy"),width,height,scale,view,verifiedSuspended)=="Match"){
                // Preserve the raw pair in a separate column. The named district
                // is now compared with the actual roster and map at this site.
                foreach(var d in town.List("Extractors")){
                    int tile=d.I("Column")+d.I("Row")*width;
                    var option=city.List("DepositDevelopmentOptions").Single(x=>x.I("TileIndex")==tile);
                    if(option.S("ExtractorDefinitionName")==d.S("Definition"))continue;
                    CheckValue(first?"ExtractorDevelopmentEntry":"ExtractorDevelopmentEntryRepeat",t,seat,0,frame,
                        id+"."+tile+".MenuAndBuilt",option.S("ExtractorDefinitionName"),d.S("Definition"),"DistinctMenuAndDistrict");
                }
                status="Match";
            }
            Mark(id+(town.List("Extractors").Any()?".DistrictAndResource":".EmptyRoster"),status);
        }
    }

    static TargetAssessment ConfirmExtractor(SimulationWitness a,SimulationWitness b,AppliedSite c,J before,J after)
    {
        if(a.Actual.I("ExtractorReadback")!=1 || b.Actual.I("ExtractorReadback")!=1 ||
            ExtractorSchema(a.Snapshot)!=1 || ExtractorSchema(b.Snapshot)!=1)
            return new("ContextOnly","ExtractorReceiptAndFundsWithoutIndependentSite");
        var start=Identified(a.Actual,"Settlements",c.Place);var end=Identified(b.Actual,"Settlements",c.Place);
        string old=AlignFacility(start,c.Initial.Home,before.P("Economy"),a.Width,a.Height,a.Scale);
        string now=AlignFacility(end,c.Last.Home,after.P("Economy"),b.Width,b.Height,b.Scale);
        if(old=="Mismatch" || now=="Mismatch")return Observed(false,"IndependentDistrictOrAccess");
        if(old!="Match" || now!="Match")return Unread("IncompleteExtractorReadback");
        return NewExtractorAtSelectedSite(start,end,b,c);
    }

    static TargetAssessment NewExtractorAtSelectedSite(J start,J end,SimulationWitness b,AppliedSite c)
    {
        bool SameCell(J site)=>site.I("Column")==c.X && site.I("Row")==c.Y;
        return Observed(!start.List("Extractors").Any(z=>SameCell(z) || z.P("Id").Value()==c.Last.Facility) &&
            end.List("Extractors").Where(SameCell).ToArray() is [var d] && d.P("Id").Value()==c.Last.Facility &&
            d.S("Ledger")==c.Resource && d.S("Definition")==c.Item && d.S("Inactive")=="None" &&
            NativeDecimal(d.P("Produced"),b.Scale)==c.Last.Own && NativeDecimal(d.P("Access"),b.Scale)==c.Last.Total,
            "NewExtractorAndResourceLedger");
    }
}
