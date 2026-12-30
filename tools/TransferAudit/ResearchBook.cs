using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static int TechnologyVersion(J sample)
    {
        bool tagged=sample.P("TechnologyReadback").ValueKind!=JsonValueKind.Undefined;
        if(tagged && (sample.I("TechnologyReadback")!=1 || sample.I("DetailSchema")!=3 ||
            sample.I("ScienceOfferReadback")!=1))return -1;
        foreach(var x in sample.List("Seats")){
            var sim=x.P("Simulation");if(!sim.Known())continue;
            if(tagged ? sim.I("TechnologyReadback")!=1 || sim.P("TechnologyBook").ValueKind==JsonValueKind.Undefined :
                sim.P("TechnologyReadback").ValueKind!=JsonValueKind.Undefined ||
                sim.P("TechnologyBook").ValueKind!=JsonValueKind.Undefined)return -1;
        }
        return tagged?1:0;
    }

    // The simulation sample is read in a separate player-scoped observer
    // before the corresponding bridge view is captured. No model text or
    // action ticket supplies a value on the simulation side.
    static (string State,string Why,int Visible,int Verified) ReadResearchBook(J view,J sim,int turn,int seat,int frame,int scale)
    {
        var meta=view.P("Meta");var panel=view.P("Technology");var book=sim.P("TechnologyBook");
        if(turn<=0 || seat<0 || frame<0 || scale<=0 || sim.I("Seat")!=seat || meta.I("EmpireIndex")!=seat ||
            meta.I("Turn")!=turn || meta.I("SandboxFrame")!=frame || !PublishedAt(sim.I("Frame"),frame) ||
            sim.I("TechnologyReadback")!=1 || !book.Known() || book.I("Viewer")!=seat ||
            book.I("Updated")<0 || book.I("Updated")>sim.I("Frame") || !HasRows(book,"Rows"))
            return ("Unavailable","NoBoundTechnologyBook",0,0);
        if(!meta.B("IsAlive"))return ("Unavailable","InactiveSeat",0,0);
        if(!HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
            !HasRows(panel,"AllTechnologies"))return ("Unavailable","IncompletePlayerView",0,0);
        var physical=book.List("Rows").ToArray();var player=panel.List("AllTechnologies").ToArray();
        int n=physical.Length,k=0;
        if(n<1 || n>4096 || physical.Any(r=>!MemoryName(r.S("Definition")) || r.I("Index")<0 ||
            r.P("Queued").ValueKind is not (JsonValueKind.False or JsonValueKind.True) || r.S("State")=="" ||
            r.B("Queued") && r.S("State")=="Completed") ||
            physical.Select(r=>r.I("Index")).Distinct().Count()!=n ||
            physical.Select(r=>r.S("Definition")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=n ||
            physical.Count(r=>r.S("State")=="Completed")!=book.I("Completed"))
            return ("Unavailable","AmbiguousNativeList",n,0);
        if(player.Length!=n || player.Select(r=>r.S("DefinitionName")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=n)
            return ("Mismatch","TechnologyList",n,0);
        var lookup=player.ToDictionary(r=>r.S("DefinitionName"),StringComparer.Ordinal);
        foreach(var a in physical){
            string name=a.S("Definition");
            if(!lookup.TryGetValue(name,out var b))return ("Mismatch","Identity",n,k);
            if(a.I("EraIndex")<0 || b.I("EraIndex")!=a.I("EraIndex"))return ("Mismatch",name+".Era",n,k);
            if(a.S("State")!=b.S("State"))return ("Mismatch",name+".State",n,k);
            if(a.P("Queued").ValueKind!=b.P("IsInQueue").ValueKind)return ("Mismatch",name+".Queue",n,k);
            if(NativeDecimal(a.P("Cost"),scale) is not decimal cost || !Price39(b,"Cost",out var price) || price!=cost)
                return ("Mismatch",name+".Cost",n,k);
            if(NativeDecimal(a.P("Invested"),scale) is not decimal used ||
                !Price39(b,"InvestedScience",out var shown) || shown!=used)
                return ("Mismatch",name+".Invested",n,k);
            k++;
        }
        if(panel.I("CompletedCount")!=book.I("Completed"))return ("Mismatch","CompletedCount",n,k);
        return ("Match","VisibleTechnologies",n,k);
    }

    void CompareResearchBook(J v,J sim,int t,int e,int frame,int scale,bool first,string basis)
    {
        var x=ReadResearchBook(v,sim,t,e,frame,scale);
        string stage=first?"SimulationTechnology":"SimulationTechnologyRepeat";
        if(basis!="AsOf"){
            CheckValue(stage,t,e,0,frame,"VisibleTechnologies","AsOf",basis,"OffClock");return;
        }
        CheckValue(stage,t,e,0,frame,x.Why,x.Visible.ToString(),x.Verified.ToString(),x.State);
    }
}
