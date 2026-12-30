using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    static int BilateralVersion(J row)=>row.P("BilateralReadback").ValueKind==JsonValueKind.Undefined?0:
        row.I("BilateralReadback")==1 && EconomyVersion(row)==1?1:-1;

    static bool ActiveEvent(J visible,int t,int seat,string load,string id,int choice)
    {
        if(t<=0 || seat<0 || load=="" || !PositiveId(id) || choice<0 || !visible.B("NarrativeListComplete") ||
            !visible.B("HasPendingNarrativeChoice"))return false;
        var events=visible.List("PendingNarrativeEvents").Where(x=>x.P("EventGuid").Value()==id).Take(2).ToArray();
        if(events is not [var menu] || menu.I("ViewerEmpireIndex")!=seat || menu.I("ObservedAtTurn")!=t ||
            menu.S("ObservedLoadId")!=load || menu.I("TriggerTurn")<0 || menu.I("TriggerTurn")>t)return false;
        var options=menu.List("Choices").Where(x=>x.I("ChoiceIndex")==choice).Take(2).ToArray();
        return options is [var row] && row.B("IsAvailable") && row.S("FailureFlags")=="None";
    }
    static bool ActiveTerms(J direct,J shown,int viewer,int other,int turn,bool agreement=false)
    {
        if(direct.ValueKind==JsonValueKind.Null && shown.ValueKind==JsonValueKind.Null)return true;
        int source=direct.I("Initiator"),dest=direct.I("Signer"),date=direct.I("Turn");
        return viewer>=0 && other>=0 && viewer!=other &&
            (source==viewer && dest==other || source==other && dest==viewer ||
                (direct.S("Status")=="Countered" || agreement && direct.S("Status")=="Refused" &&
                 direct.S("Category") is "Information" or "Military" or "Cultural" or "Economical") &&
                source==dest && (source==viewer || source==other)) && date>=0 && date<=turn &&
            shown.I("InitiatorEmpireIndex")==source && shown.I("SignerEmpireIndex")==dest && shown.I("TurnProposed")==date &&
            direct.S("Category") is not ("" or "None") && direct.S("Category")==shown.S("Category") &&
            direct.S("Status") is not ("" or "None") && direct.S("Status")==shown.S("Status");
    }
    static bool SameContact(J row,J shown,int owner,int peer)=>owner>=0 && peer>=0 && peer!=owner &&
        row.I("Viewer")==owner && row.I("Peer")==peer && shown.I("OtherEmpireIndex")==peer &&
        shown.B("IsFullyKnown") && shown.At("Conflict.ViewerEmpireIndex").D()==owner &&
        shown.At("Conflict.PartnerEmpireIndex").D()==peer;

    void CompareDecisions(J v,J direct,int t,int seat,int frame,int scale,bool first)
    {
        void Record(string stage,string key,string x,string y,string? status=null)=>
            CheckValue(first?stage:stage+"Repeat",t,seat,0,frame,key,x,y,status);
        const string dip="SimulationRelations",choices="SimulationNarrative";
        if(direct.I("BilateralReadback")!=1 || direct.I("Seat")!=seat || !PublishedAt(direct.I("Frame"),frame) ||
            v.At("Meta.EmpireIndex").D()!=seat || v.At("Meta.Turn").D()!=t || v.At("Meta.SandboxFrame").D()!=frame){
            Record(dip,"Clock","bound","","Unavailable");return;
        }
        var actual=direct.List("Partners").ToArray();
        var ui=v.P("Diplomacy").List("MajorRelations").Where(row=>row.B("IsFullyKnown")).ToArray();
        if(direct.P("Partners").ValueKind!=JsonValueKind.Array || v.At("Diplomacy.MajorRelations").ValueKind!=JsonValueKind.Array)
            Record(dip,"ContactSet","known","","Unavailable");
        else{
            var ids=actual.Select(x=>x.I("Peer")).Order().ToArray();
            bool same=ids.Distinct().Count()==ids.Length && ids.All(i=>i>=0&&i!=seat) &&
                ids.SequenceEqual(ui.Select(x=>x.I("OtherEmpireIndex")).Order());
            Record(dip,"ContactSet","bound",same?"bound":"different");
            foreach(int peer in ids.Distinct()){
                var sim=actual.Where(x=>x.I("Peer")==peer).ToArray();
                var panels=ui.Where(x=>x.I("OtherEmpireIndex")==peer).ToArray();
                string label="E"+peer+".";
                if(sim is not [var row] || panels is not [var panel] || !SameContact(row,panel,seat,peer)){
                    Record(dip,label+"Identity","bound","unbound");continue;
                }
                Record(dip,label+"State",row.S("State"),panel.S("DiplomaticState"));
                Record(dip,label+"Since",row.P("Since").Value(),panel.P("TurnWhenStateBegun").Value());
                Record(dip,label+"Stalled",row.P("Stalled").Value(),panel.At("Conflict.HasStalled").Value());
                foreach(string kind in new[]{"Military","Economical","Cultural","Information"})
                    Record(dip,label+"Level."+kind,row.At("Levels."+kind).Value(),panel.At("CurrentLevels."+kind).Value());
                if(row.S("State")=="War" && row.P("War").Known()){
                    Record(dip,label+"WarBeginning",row.At("War.Turn").Value(),panel.P("WarStartingTurn").Value());
                    Record(dip,label+"WarInitiator",row.At("War.Initiator").Value(),panel.P("WarInitiatorEmpireIndex").Value());
                }
                foreach(string kind in new[]{"Treaty","Agreement"}){
                    var expected=row.P(kind);var shown=panel.P("Conflict").P(kind);
                    Record(dip,label+kind,"bound",ActiveTerms(expected,shown,seat,peer,t,kind=="Agreement")?"bound":"different");
                    if(expected.Known() && shown.P("BribeExact").Known())
                        Record(dip,label+kind+".Bribe",NativeDecimal(expected.P("Bribe"),scale) is decimal q?Number(q):"",
                            shown.P("BribeExact").Value());
                }
            }
        }
        var events=v.P("EventsAndNotifications");
        if(direct.P("Narrative").ValueKind!=JsonValueKind.Array || !events.B("NarrativeListComplete") ||
            events.P("PendingNarrativeEvents").ValueKind!=JsonValueKind.Array){
            Record(choices,"SeenMenus","known","","Unavailable");return;
        }
        var known=direct.List("Narrative").ToArray();
        var pending=events.List("PendingNarrativeEvents").ToArray();
        string[] idsNow=pending.Select(a=>a.P("EventGuid").Value()).Order().ToArray();
        bool eventBinding=known.All(x=>x.I("Viewer")==seat && x.I("Trigger")>=0 && x.I("Trigger")<=t &&
            x.P("Choice").D()>=-1 && PositiveId(x.P("Id").Value())) &&
            known.Select(x=>x.P("Id").Value()).Distinct().Count()==known.Length &&
            known.Where(x=>x.P("Choice").D()==-1).Select(x=>x.P("Id").Value()).Order().SequenceEqual(idsNow);
        Record(choices,"SeenMenus","bound",eventBinding?"bound":"different");
        if(eventBinding)foreach(var row in pending){
            var item=known.Single(x=>x.P("Id").Value()==row.P("EventGuid").Value());
            Record(choices,item.P("Id").Value()+".Trigger",item.P("Trigger").Value(),row.P("TriggerTurn").Value());
            Record(choices,item.P("Id").Value()+".Scope","bound",row.I("ViewerEmpireIndex")==seat &&
                row.I("ObservedAtTurn")==t && row.S("ObservedLoadId")==v.At("Meta.LoadId").Value()?"bound":"other");
        }
    }
}
