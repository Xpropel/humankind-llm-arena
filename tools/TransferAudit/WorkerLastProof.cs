using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    private readonly Dictionary<(int Turn,int Seat,int Sequence,int Frame,string ActionId),string> lastWorkers=[];

    static string WorkerClosingDetail(J p,J args,J before,J after,int t,int e,int f)
    {
        J a=before.P("Meta"),b=after.P("Meta");
        string id=p.S("settlementGuid"),from=p.S("workplace"),to=p.S("toWorkplace");
        string[] names=["Food","Industry","Money","Science"];
        if(a.I("Turn")!=t || b.I("Turn")!=t || a.I("EmpireIndex")!=e || b.I("EmpireIndex")!=e ||
            a.I("SandboxFrame")<0 || a.I("SandboxFrame")>=f || b.I("SandboxFrame")!=f ||
            a.S("GameId")=="" || a.S("LoadId")=="" || a.S("GameId")!=b.S("GameId") ||
            a.S("LoadId")!=b.S("LoadId") || a.S("BridgeVersion")!=b.S("BridgeVersion") ||
            !HasRows(before,"UnavailableSections") || !HasRows(after,"UnavailableSections") ||
            before.List("UnavailableSections").Any() || after.List("UnavailableSections").Any() ||
            !PositiveId(id) || !names.Contains(from) || !names.Contains(to) || from==to ||
            !int.TryParse(p.S("delta"),out int count) || count<=0 ||
            args.P("cityId").Value()!=id || args.P("delta").Value()!=p.S("delta") ||
            !string.Equals(args.S("job"),from,StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(args.S("toJob"),to,StringComparison.OrdinalIgnoreCase))return "";
        J[] Find(J v)=>v.List("Settlements").Where(x=>x.P("SettlementGuid").Value()==id).Take(2).ToArray();
        if(Find(before) is not [var old] || Find(after) is not [var now] ||
            old.S("Status")!="City" || now.S("Status")!="City" || old.I("TileIndex")<0 ||
            old.I("TileIndex")!=now.I("TileIndex"))return "";
        decimal? Population(J x)=>x.At("LiveMeasures.ExactYields.Population").D()??x.P("Population").D();
        if(Population(old) is not decimal pop || pop<0 || pop!=decimal.Truncate(pop) || Population(now)!=pop)return "";
        var prior=old.List("Workplaces").ToArray();var latest=now.List("Workplaces").ToArray();
        if(prior.Length!=4 || latest.Length!=4)return "";
        int? Natural(J item,string name)=>item.P(name).ValueKind==JsonValueKind.Number &&
            item.P(name).D() is decimal value && value>=0 && value<int.MaxValue && value==decimal.Truncate(value)?(int)value:null;
        long total=0;var report=new Dictionary<string,string>();
        foreach(string job in names){
            if(prior.Where(x=>x.S("WorkplaceType")==job).ToArray() is not [var start] ||
               latest.Where(x=>x.S("WorkplaceType")==job).ToArray() is not [var end] ||
               Natural(start,"AssignedPopulation") is not int n || Natural(end,"AssignedPopulation") is not int m ||
               Natural(start,"MaxSlots") is not int cap || Natural(end,"MaxSlots")!=cap || n>cap || m>cap ||
               m-n!=(job==from?-count:job==to?count:0))return "";
            total+=n;report.Add(job,FormattableString.Invariant($"{job}={n}->{m}"));
        }
        if(total>pop || Natural(old.P("UiInputs"),"AssignedPopulation")!=total ||
            Natural(now.P("UiInputs"),"AssignedPopulation")!=total)return "";
        return $" cityId={id} workers {report[from]} {report[to]}";
    }

    void NoteLastWorkers(J tool,J a,J p,J args,J b,J f,int t,int e,int frame)
    {
        if(a.S("ActionType")!="adjust_workplace_population" || a.S("OrderType")!="OrderMoveWorkplacePopulation" ||
            tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=1 || !tool.B("Succeeded") ||
            tool.At("Delivery.InputFrame").D()!=b.At("Meta.SandboxFrame").D() ||
            tool.At("Delivery.ReturnedFrame").D()!=frame || a.S("ActionId")=="")return;
        var key=(t,e,tool.I("ProviderCallSequence"),frame,a.S("ActionId"));
        if(!lastWorkers.TryAdd(key,WorkerClosingDetail(p,args,b,f,t,e,frame)))lastWorkers[key]="";
    }

    private readonly Dictionary<(int Turn,int Seat,int Sequence,int Frame,string ActionId),string> lastExpert=[];

    static string ClosingExpertDetail(J tool,J action,ActionWitness w)
    {
        var b=w.Before.P("Meta");var f=w.After.P("Meta");
        string id=w.Parameters.S("settlementGuid");
        if(w.Delivery!="LastBatch" || !w.Primary.Known() || w.Kind!="set_assignment_policy" ||
            w.Order!="OrderSetAssignmentPolicyExpert" || action.S("ActionId")=="" ||
            action.S("ActionType")!=w.Kind || action.S("OrderType")!=w.Order || !SuccessfulOrder(action) ||
            action.S("Outcome")!="Applied" || tool.S("ToolName")!="city_admin" || !tool.B("Succeeded") ||
            tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=1 || w.T<1 || w.Seat<0 ||
            b.I("Turn")!=w.T || f.I("Turn")!=w.T || b.I("EmpireIndex")!=w.Seat || f.I("EmpireIndex")!=w.Seat ||
            b.S("GameId")=="" || b.S("LoadId")=="" || b.S("GameId")!=f.S("GameId") || b.S("LoadId")!=f.S("LoadId") ||
            b.S("BridgeVersion")!=f.S("BridgeVersion") || b.I("SandboxFrame")<0 || b.I("SandboxFrame")>=w.Frame ||
            f.I("SandboxFrame")!=w.Frame || tool.At("Delivery.InputFrame").D()!=b.I("SandboxFrame") ||
            tool.At("Delivery.ReturnedFrame").D()!=w.Frame || b.I("SeatObservationSequence")<=0 ||
            b.I("SeatObservationSequence")>=f.I("SeatObservationSequence") ||
            !HasRows(w.Before,"UnavailableSections") || !HasRows(w.After,"UnavailableSections") ||
            w.Before.List("UnavailableSections").Any() || w.After.List("UnavailableSections").Any())return "";
        J[] Find(J v)=>v.List("Settlements").Where(s=>s.P("SettlementGuid").Value()==id).Take(2).ToArray();
        if(Find(w.Before) is not [var old] || Find(w.After) is not [var now] ||
            old.I("TileIndex")<0 || old.I("TileIndex")!=now.I("TileIndex") ||
            old.I("MainTerritoryIndex")<0 || old.I("MainTerritoryIndex")!=now.I("MainTerritoryIndex") ||
            AssignmentAt(old,false) is not {} start || AssignmentAt(now,false) is not {Expert:true} current ||
            start.SameAs(current) || !AssignmentSelected(w,current))return "";
        return $" cityId={id} observedExpert={string.Join(",",current.Order)}";
    }

    void NoteLastExpert(J tool,J action,ActionWitness w)
    {
        var key=(w.T,w.Seat,tool.I("ProviderCallSequence"),w.Frame,action.S("ActionId"));
        if(!lastExpert.TryAdd(key,ClosingExpertDetail(tool,action,w)))lastExpert[key]="";
    }

    string LastExpertDetail(int t,int e,int frame,J tool,J action,J next)
    {
        if(!next.Known() || !Valid(next) || next.I("Turn")!=t+1 || next.I("EmpireIndex")!=e ||
            next.I("Round")!=1 || next.I("SubPhaseIndex")!=1 || !LaterResponse(tool.I("ProviderCallSequence"),next.I("CallSequence")) ||
            !openings.TryGetValue((t+1,e),out int opening) || opening<frame)return "";
        return lastExpert.GetValueOrDefault((t,e,tool.I("ProviderCallSequence"),frame,action.S("ActionId")),"");
    }

    string LastWorkerDetail(int t,int e,int frame,J tool,J action,J next)
    {
        if(!next.Known() || next.I("Turn")!=t+1 || next.I("EmpireIndex")!=e || next.I("Round")!=1 ||
            next.I("SubPhaseIndex")!=1 || !LaterResponse(tool.I("ProviderCallSequence"),next.I("CallSequence")) ||
            !openings.TryGetValue((t+1,e),out int opening) || opening<frame)return "";
        return lastWorkers.GetValueOrDefault((t,e,tool.I("ProviderCallSequence"),frame,action.S("ActionId")),"");
    }
}
