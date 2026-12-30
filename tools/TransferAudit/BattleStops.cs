using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    readonly List<object> battleStops=[];
    static bool NotPosted(J later,J[] history,int t,int e,int seq)
    {
        var d=later.P("Delivery");string call=later.S("ToolCallId");
        return !later.B("Succeeded") && later.S("ErrorCode")=="HaltedForRefresh" &&
            later.I("Turn")==t && later.I("EmpireIndex")==e && later.I("ProviderCallSequence")==seq &&
            later.I("OrderRows")==0 && later.I("VerifiedActions")==0 && later.P("PendingVerification").ValueKind==JsonValueKind.False &&
            later.S("ReceiptId")=="" && !later.P("Observation").Known() && call!="" &&
            d.I("InputFrame")>=0 && d.I("InputFrame")==d.I("ReturnedFrame") &&
            d.P("InputObservation").D()>0 && d.P("ReturnedObservation").D()==d.P("InputObservation").D() &&
            !history.Any(row=>row.I("Turn")==t && row.I("EmpireIndex")==e && row.S("ToolCallId")==call);
    }
    static bool ContainsHalt(string body,string battle,string action,string reason,string earlier,string lead,string current,bool pending)
    {
        if(!PositiveId(battle) || current=="" || earlier=="" || earlier==current || reason=="" || action=="")return false;
        if(!body.StartsWith("ERROR [HaltedForRefresh]: `battle_command` for `battleId="+battle+"` (`"+action+"`)",StringComparison.Ordinal) ||
           !body.Contains("was NOT sent because earlier `"+earlier+"` (`"+reason+"`)") ||
           !body.Contains("Refresh `battle:"+battle+"`") || !body.Contains(lead))return false;
        bool In(string name,string id){
            string pattern=name+"=[";
            var parts=body.Split(pattern);
            if(parts.Length!=2)return false;
            var tail=parts[1].Split(']');
            return tail.Length>=2 && tail[0].Split(',').Count(k=>k==id)==1;
        }
        string response=pending?"PendingOrUnverified":"Executed";
        return In("HaltedForRefresh",current) && !In("Executed",current) && !In("PendingOrUnverified",current) &&
            !In("Rejected",current) && In(response,earlier) && !In("HaltedForRefresh",earlier) &&
            !In("Rejected",earlier) && !In(pending?"Executed":"PendingOrUnverified",earlier);
    }

    void CheckStoppedBattle(J tool,J call,J[] issued,string body,string? delivery,bool bound)
    {
        if(tool.S("ToolName")!="battle_command" || tool.S("ErrorCode")!="HaltedForRefresh")return;
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round"),seq=tool.I("ProviderCallSequence");
        var d=tool.P("Delivery");int frame=d.I("ReturnedFrame");
        string id=tool.S("ToolCallId");
        var arg=Parse(tool.S("ArgumentsJson"));
        string battle=arg.P("battleId").Value(),action=arg.S("action");
        var earlier=issued.TakeWhile(x=>x.S("ToolCallId")!=id).Where(x=>x.S("ToolName")=="battle_command" &&
            Parse(x.S("ArgumentsJson")).P("battleId").Value()==battle && x.I("OrderRows")>0 &&
            (x.I("VerifiedActions")>0 || x.B("PendingVerification"))).ToArray();
        bool stop=bound && PositiveId(battle) && NotPosted(tool,orders,t,e,seq) && call.I("CallSequence")==seq &&
            call.I("Turn")==t && call.I("EmpireIndex")==e && call.I("Round")==r;
        bool cause=false,explains=false;
        if(stop && earlier is [var prior]){
            var args=Parse(prior.S("ArgumentsJson"));bool pending=prior.B("PendingVerification");
            var dispatched=orders.Where(a=>a.I("Turn")==t && a.I("EmpireIndex")==e && a.I("Round")==r &&
                a.I("SubPhaseIndex")==call.I("SubPhaseIndex") && a.S("ToolCallId")==prior.S("ToolCallId") &&
                a.S("ReceiptId")!="" && a.S("ReceiptId")==prior.S("ReceiptId")).ToArray();
            cause=prior.At("Delivery.ReturnedFrame").D()<=frame && prior.At("Delivery.ReturnedObservation").D()>0 &&
                prior.At("Delivery.ReturnedObservation").D()<=d.P("InputObservation").D() &&
                dispatched is [var anchor] && anchor.At("Parameters.battleGuid").Value()==battle &&
                (pending?anchor.S("Outcome")=="PendingOrUnverified":anchor.S("Outcome")=="Applied" && SuccessfulOrder(anchor)) &&
                (anchor.S("ActionType")!="battle_tactical" || anchor.At("Parameters.operation").Value()==args.S("action"));
            string lead=$"[SeatObsSeq={d.P("ReturnedObservation").Value()}, Frame=F{frame}]";
            explains=cause && ContainsHalt(body,battle,action,args.S("action"),prior.S("ToolCallId"),lead,id,pending);
        }
        string actor=arg.P("battleUnitId").Value();
        string coordinate=arg.P("x").D() is not null && arg.P("y").D() is not null?" cell=("+arg.P("x").Value()+","+arg.P("y").Value()+")":"";
        bool explicitSelection=PositiveId(actor) && body.Contains("requested battleUnitId="+actor+coordinate+" was NOT sent");
        CheckValue("BattleStop",t,e,r,frame,"NoPost","yes",stop?"yes":"no");
        CheckValue("BattleStop",t,e,r,frame,"Cause","bound",cause?"bound":"absent");
        CheckValue("BattleStop",t,e,r,frame,"Delivered","bound",explains?"bound":"missing",delivery);
        CheckValue("BattleStop",t,e,r,frame,"Selection","identified",explicitSelection?"identified":"",
            delivery??(explicitSelection?null:"CallIdOnly"));
        battleStops.Add(new{Turn=t,Seat=e,Round=r,Sequence=seq,Frame=frame,Battle=battle,Action=action,
            RequestedActor=actor,ZeroSubmitted=stop,PrecedingEffect=cause,ExplanationDelivered=delivery==null&&explains,
            IdentifiesActorAndCell=delivery==null&&explicitSelection});
    }

    static void StopControls(Action<bool,string> verify)
    {
        var row=JsonSerializer.SerializeToElement(new{ErrorCode="HaltedForRefresh",Turn=93,EmpireIndex=2,ProviderCallSequence=135,OrderRows=0,
            VerifiedActions=0,PendingVerification=false,ToolCallId="B",Delivery=new{InputFrame=375,ReturnedFrame=375,InputObservation=5137,ReturnedObservation=5137}});
        bool None(params J[] audit)=>NotPosted(row,audit,93,2,135);
        verify(None() && !None(JsonSerializer.SerializeToElement(new{Turn=93,EmpireIndex=2,ToolCallId="B"})) &&
            None(JsonSerializer.SerializeToElement(new{Turn=93,EmpireIndex=0,ToolCallId="B"})) &&
            !NotPosted(row,[],93,2,136),"12.halt-is-not-a-rejection-by-game");
        string text="ERROR [HaltedForRefresh]: `battle_command` for `battleId=5064` (`move_unit`) requested battleUnitId=5076 cell=(21,23) was NOT sent because earlier `A` (`move_unit`) "+
            "altered or may have altered this battle's occupancy/visibility [SeatObsSeq=5137, Frame=F375]. Refresh `battle:5064` before issuing another order. "+
            "BatchBreakdown: Executed=[A] | HaltedForRefresh=[B] | Rejected=[none] | PendingOrUnverified=[none]";
        bool Shown(string s,bool pending=false)=>ContainsHalt(s,"5064","move_unit","move_unit","A","[SeatObsSeq=5137, Frame=F375]","B",pending);
        verify(Shown(text) && !Shown(text.Replace("5064","5065")) && !Shown(text.Replace("5137","5138")) &&
            !Shown(text.Replace("earlier `A`","earlier `Other`")) && !Shown(text.Replace("[B]","[BB]")),"12.bound-stop-report");
        string waiting=text.Replace("Executed=[A]","Executed=[none]").Replace("PendingOrUnverified=[none]","PendingOrUnverified=[A]");
        verify(Shown(waiting,true) && !Shown(waiting) && !Shown(text,true) &&
            !Shown(text.Replace("Rejected=[none]","Rejected=[B]")),"12.pending-is-a-different-disposition");
    }
}
