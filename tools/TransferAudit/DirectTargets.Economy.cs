using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    static TargetAssessment EconomicTarget(ActionWitness w,SimulationWitness a,SimulationWitness b)
    {
        var p=w.Parameters;
        if(a.Actual.I("EconomicReadback")!=1 || b.Actual.I("EconomicReadback")!=1)
            return Unread("NoEconomyChannel");
        static bool Roster(J frame)=>HasRows(frame,"Settlements") &&
            UniquePositive(frame.List("Settlements").Select(x=>x.P("Id").Value()));
        if(!Roster(a.Actual)||!Roster(b.Actual))return Unread("NoUniqueSettlements");
        if(w.Kind is "found_outpost" or "goto_and_settle"){
            if(!int.TryParse(p.S("tileIndex"),out int target) || target<0 || target>=(long)b.Width*b.Height ||
                !bool.TryParse(p.S("convertIntoCity"),out bool asCity))return Observed(false,"SettlementDestination");
            var fresh=b.Actual.List("Settlements").Where(x=>TileOf(x,b)==target).ToArray();
            var founder=Identified(a.Actual,"Armies",p.S("armyGuid"));
            var visible=w.After.List("Settlements").Where(x=>x.I("TileIndex")==target).ToArray();
            bool newSite=founder.Known() && (w.Kind=="goto_and_settle" || TileOf(founder,a)==target) &&
                fresh is [var site] && visible is [var seen] && seen.P("SettlementGuid").Value()==site.P("Id").Value() &&
                site.S("Status")==seen.S("Status") && (asCity?site.S("Status")=="City":site.S("Status") is "Camp" or "BeingSettled") &&
                a.Actual.List("Settlements").All(x=>TileOf(x,a)>=0 && TileOf(x,a)!=target && x.P("Id").Value()!=site.P("Id").Value());
            if(!newSite)return Observed(false,"NewSettlementAndFounder");
            if(w.Kind=="goto_and_settle"){
                var arrived=Identified(b.Actual,"Armies",p.S("armyGuid"));
                if(!arrived.Known() || TileOf(arrived,b)!=target || TileOf(founder,a)<0 || TileOf(founder,a)==target ||
                    a.Actual.List("Armies").Concat(b.Actual.List("Armies")).Any(x=>
                        x.P("Id").Value()!=p.S("armyGuid") && TileOf(x,a)==target))
                    return new("ContextOnly","NewSiteWithoutFounderArrival");
            }
            return Observed(true,"NewSettlementAndFounder");
        }
        string id=p.S("settlementGuid");
        var old=Identified(a.Actual,"Settlements",id);var now=Identified(b.Actual,"Settlements",id);
        if(!old.Known() || !now.Known())return Unread("NoCityPair");
        if(TileOf(old,a)<0 || TileOf(old,a)!=TileOf(now,b))return Observed(false,"CityCoordinates");
        if(w.Kind=="evolve_outpost_to_city")
            return Observed(old.S("Status")=="Camp" && now.S("Status") is "Evolving" or "City","CampEvolvingOrCity");
        if(w.Kind=="adjust_workplace_population"){
            if(old.S("Status")!="City" || now.S("Status")!="City")return Unread("NotAWorkplace");
            return WorkerTarget(p,old.P("Jobs"),now.P("Jobs"),a.Scale);
        }
        return ConstructionTarget(w.Kind,p,old.P("Construction"),now.P("Construction"),a,b,
            w.Before.List("Settlements").Where(s=>s.P("SettlementGuid").Value()==id).ToArray(),
            w.After.List("Settlements").Where(s=>s.P("SettlementGuid").Value()==id).ToArray());
    }

    static TargetAssessment WorkerTarget(J p,J old,J now,int scale)
    {
        string from=p.S("workplace"),to=p.S("toWorkplace");
        string[] kinds=["Food","Industry","Money","Science"];
        const string name="ExactSpecialistTransfer";
        if(!kinds.Contains(from)||!kinds.Contains(to)||from==to || !int.TryParse(p.S("delta"),out var delta)||delta<=0)
            return new("OutsideScope","NoPairedSpecialties");
        if(old.I("Assigned")<0 || now.I("Assigned")<0 || NativeDecimal(old.P("Idle"),scale)==null ||
            NativeDecimal(now.P("Idle"),scale)==null)return Unread("NoAssignedCounts");
        decimal before=0,after=0;
        bool match=old.I("Assigned")==now.I("Assigned") && old.P("Idle").D()==now.P("Idle").D() &&
            NativeDecimal(old.P("Idle"),scale) is decimal idle && idle>=0 && idle==decimal.Truncate(idle);
        foreach(string kind in kinds){
            var n=NativeDecimal(old.P(kind),scale);var m=NativeDecimal(now.P(kind),scale);
            var cap=NativeDecimal(old.P(kind+"Slots"),scale);var max=NativeDecimal(now.P(kind+"Slots"),scale);
            if(n==null || m==null || cap==null || max==null)return Unread("MissingJobs");
            before+=n.Value;after+=m.Value;
            match&=n>=0 && m>=0 && n<=cap && m<=max && n==decimal.Truncate(n.Value) &&
                m-n==(kind==from?-delta:kind==to?delta:0);
        }
        return Observed(match && before==old.I("Assigned") && after==now.I("Assigned"),name);
    }

    static TargetAssessment ConstructionTarget(string kind,J p,J old,J now,SimulationWitness a,SimulationWitness b,
        J[] earlier,J[] later)
    {
        if(!HasRows(old,"Items")||!HasRows(now,"Items") || earlier.Length!=1 || later.Length!=1)
            return Unread("NoProductionRows");
        bool Mapped(J source,J shown,SimulationWitness frame){
            var native=source.List("Items").ToArray();var copy=shown.List("ConstructionQueue").ToArray();
            if(!HasRows(shown,"ConstructionQueue") || !UniquePositive(native.Select(x=>x.P("Id").Value())) ||
                source.I("Count")!=native.Length || copy.Length!=native.Length)return false;
            for(int i=0;i<copy.Length;i++){
                var x=native[i];var y=copy[i];bool shared=y.S("Category")=="EmpireWideConstructionParticipation";
                if(y.I("QueueIndex")!=i || x.P("Id").Value()!=y.P("ConstructionId").Value() ||
                    x.S("Definition")=="" || x.S("Definition")!=y.S("DefinitionName") ||
                    x.P("Shared").ValueKind!=(shared?JsonValueKind.True:JsonValueKind.False) ||
                    !ExactQueueSite(x,y,frame.Width,frame.Height))return false;
            }
            return true;
        }
        if(!Mapped(old,earlier[0],a)||!Mapped(now,later[0],b))return Observed(false,"DisplayedProductionRows");
        var before=old.List("Items").ToArray();var after=now.List("Items").ToArray();
        static (string,string,int,int,bool) Identity(J x)=>(x.P("Id").Value(),x.S("Definition"),x.I("Column"),x.I("Row"),x.B("Shared"));
        if(kind==PlaceShared)return Observed(before.Select(Identity).SequenceEqual(after.Select(Identity)),"SameQueueAfterPlacement");
        if(kind=="reorder_construction"){
            if(!int.TryParse(p.S("fromIndex"),out int from) || !int.TryParse(p.S("toIndex"),out int to) ||
                from<0 || from>=before.Length || to<0 || to>=before.Length || from==to)
                return Observed(false,"ConstructionEditIndices");
            var ids=before.Select(Identity).ToList();
            var selected=ids[from];
            ids.RemoveAt(from);ids.Insert(to,selected);
            return Observed(ids.SequenceEqual(after.Select(Identity)),"ExactConstructionPermutation");
        }
        if(kind=="remove_construction"){
            bool removed=int.TryParse(p.S("constructionIndex"),out int i) && i>=0 && i<before.Length &&
                before.Where((_,j)=>i!=j).Select(Identity).SequenceEqual(after.Select(Identity));
            return Observed(removed,"ConstructionRemoved");
        }
        bool shared=kind=="participate_shared_project";
        bool front=shared;
        if(!shared && !bool.TryParse(p.S("atTop"),out front))return Observed(false,"MissingQueuePosition");
        var fresh=after.ExceptBy(before.Select(x=>x.P("Id").Value()),x=>x.P("Id").Value()).ToArray();
        if(fresh is not [var row])return Observed(false,"NoSingleAddedRow");
        bool placed=p.P("tileIndex").Known()? TileOf(row,b)>=0 && row.B("Placed") && p.S("tileIndex")==TileOf(row,b).ToString():
            row.P("Placed").ValueKind==JsonValueKind.False;
        int position=front?0:after.Length-1;
        bool added=placed && row.B("Shared")==shared && row.S("Definition")==p.S("constructibleName") &&
            Identity(row)==Identity(after[position]) &&
            before.Select(Identity).SequenceEqual(after.Where((_,i)=>i!=position).Select(Identity));
        return Observed(added,shared?"ProjectMembershipNotPoolAmount":"ConstructionInsertedAtTarget");
    }
}
