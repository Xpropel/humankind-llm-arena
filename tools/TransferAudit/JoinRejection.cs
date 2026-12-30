using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static bool IsPathStop(J a)=>a.S("Outcome")=="Rejected" && a.P("Succeeded").ValueKind==JsonValueKind.False &&
        a.P("IsTimeout").ValueKind==JsonValueKind.False && a.P("OrderType").ValueKind==JsonValueKind.String &&
        a.S("OrderType")=="" && a.S("OrderResponse")=="PlayerPathUnavailable" && a.S("PathResultStatus")=="Fail" &&
        a.P("PostOrderResponse").ValueKind==JsonValueKind.Null && a.P("PostOrderResponseValue").ValueKind==JsonValueKind.Null &&
        a.S("Message").Contains("No order sent.",StringComparison.Ordinal);
    const string MissingRoute="A complete player route could not be confirmed. No order sent.";
    // An adjacent public failure and an undisclosed route status have different
    // receipts. Neither produced an OrderGoToAndJoinBattle, but only one has Fail.
    static bool IsUnconfirmedRoute(J a)=>a.S("ActionType")=="goto_and_join_battle" && a.S("Outcome")=="Rejected" &&
        a.P("Succeeded").ValueKind==JsonValueKind.False && a.P("IsTimeout").ValueKind==JsonValueKind.False &&
        a.P("OrderType").ValueKind==JsonValueKind.String && a.S("OrderType")=="" &&
        a.S("OrderResponse")=="PlayerPathUnavailable" && a.S("Message")==MissingRoute &&
        new[]{"PathResultStatus","PostOrderResponse","PostOrderResponseValue","ValidationFrame","ValidationStatus",
            "ValidationReadings","EngineFailureFlags","FailureCode"}.All(k=>a.P(k).ValueKind==JsonValueKind.Null);
    static bool UnconfirmedRouteBody(string body,string actor,int horizon)
    {
        if(!PositiveId(actor) || horizon<=0)return false;
        string header="ERROR [PlayerPathUnavailable] "+MissingRoute+$" You selected maxTurns={horizon} for move_reinforce. ";
        string guide=$"check range:{actor}:{horizon} before retrying move_reinforce, and use army_upkeep(op=\"reinforce\") only if DirectJoin=true. No automatic retry.";
        return body==header+"Ordinary pathfinding treats active battle arena tiles as blocked; "+guide ||
            body==header+"No route status was disclosed. No battle order was posted. Please "+guide;
    }
    static bool RefusedJoin(J a,int frame,string[] flags)
    {
        var probes=a.List("ValidationReadings").ToArray();
        bool rejected=probes.Count(x=>x.S("Source")=="DepartmentOfBattles.ValidateOrderJoinBattle" &&
            x.P("Accepted").ValueKind==JsonValueKind.False)==1;
        var readings=probes.Where(x=>x.S("Source") is "DepartmentOfBattles.GetCommonBattleReinforcementFailureFlag" or
            "DepartmentOfBattles.GetBattleReinforcementFailureFlag").SelectMany(x=>x.List("Masks"))
            .Where(y=>y.S("EnumType")=="BattleReinforcementFailureFlags")
            .SelectMany(x=>x.List("Names")).Select(z=>z.Value()).ToArray();
        return frame>=0 && a.I("ValidationFrame")==frame && a.S("ValidationStatus")=="Rechecked" && rejected &&
            !probes.Any(x=>x.B("Accepted")) && a.S("OrderType")=="OrderJoinBattle" && a.S("OrderResponse")=="Invalid" &&
            a.S("PostOrderResponse")=="Invalid" && a.I("PostOrderResponseValue")==2 && a.S("Outcome")=="Rejected" &&
            a.P("Succeeded").ValueKind==JsonValueKind.False && a.P("IsTimeout").ValueKind==JsonValueKind.False &&
            flags.Length>0 && flags.All(x=>!string.IsNullOrWhiteSpace(x)) &&
            flags.Distinct().Count()==flags.Length && readings.Distinct().Order().SequenceEqual(flags.Order());
    }

    void ReviewDeclinedJoin(J tool,J a,J primary,string body,string? delivery)
    {
        int t=a.I("Turn"),e=a.I("EmpireIndex"),r=a.I("Round");
        var p=a.P("Parameters");var arg=Parse(tool.S("ArgumentsJson"));var proof=tool.P("Delivery");
        int start=proof.I("InputFrame"),end=proof.I("ReturnedFrame");
        bool move=a.S("ActionType")=="goto_and_join_battle";
        string label=move?"Path":"Direct";
        void Record(string key,bool ok,bool answer=false)=>CheckValue(answer?"DeclinedJoinFeedback":"DeclinedJoin",t,e,r,
            start,label+"."+key,"1",ok?"1":"0",answer?delivery:null);
        string actor=p.S("armyGuid"),id=p.S("battleGuid");
        Record("Bound",primary.Known() && SameData(a.P("ValidationReadings"),primary.P("ValidationReadings")) &&
            primary.S("Message")==a.S("Message") && primary.I("OutcomeKind")==0 && PositiveId(actor) && PositiveId(id) &&
            arg.P("armyId").Value()==actor && arg.P("battleId").Value()==id &&
            arg.S("op")== (move?"move_reinforce":"reinforce") && tool.I("VerifiedActions")==0 &&
            tool.P("Succeeded").ValueKind==JsonValueKind.False && tool.S("ErrorCode")==a.S("OrderResponse"));
        var index=views.Where(x=>x.I("Seat")==e && x.I("Turn")==t && x.S("ToolName")==tool.S("ToolName") &&
            x.S("ActionId")==a.S("ActionId") && x.S("ActionType")==a.S("ActionType")).OrderBy(x=>x.I("Seq")).ToArray();
        if(index is not [var first,var last] || first.S("Stage")!="pre_action" || last.S("Stage")!="post_reject" ||
            first.I("SandboxFrame")!=start || last.I("SandboxFrame")!=end || start<0 || end<start || first.I("Seq")>=last.I("Seq")){
            Record("Views",false);return;
        }
        J Read(J x)=>ReadView(x.S("RelativePath"),t,e,x.I("SandboxFrame"),x.S("Sha256"),false);
        var before=Read(first);var after=Read(last);
        J[] Armies(J v)=>v.P("Military").List("OwnArmies").Where(x=>x.I("OwnerEmpireIndex")==e && x.P("ArmyGuid").Value()==actor).ToArray();
        var old=Armies(before);var now=Armies(after);
        var fight=before.P("Military").List("ActiveBattles").Where(x=>x.P("BattleGuid").Value()==id).ToArray();
        if(old.Length!=1 || now.Length!=1 || fight.Length!=1){Record("Views",false);return;}
        Record("Views",old[0].I("TileIndex")>=0 && now[0].I("TileIndex")==old[0].I("TileIndex") &&
            fight[0].At("ViewerTurn.EmpireIndex").D()==e && fight[0].P("ViewerTurn").B("OwnContenderVerified"));
        if(move){
            int x=arg.I("x"),y=arg.I("y"),width=before.P("Meta").I("WorldWidth");
            Record("Target",x>=0 && y>=0 && x<width && y<before.P("Meta").I("WorldHeight") &&
                ((long)width*y+x).ToString()==p.S("tileIndex") && arg.I("maxTurns")>0 && arg.I("maxTurns").ToString()==p.S("maxTurns"));
            if(IsUnconfirmedRoute(a)){
                Record("StatusUndisclosed",!Dispatched(a) && primary.P("PathResultStatus").ValueKind==JsonValueKind.Null &&
                    primary.S("Message")==MissingRoute);
                Record("NoPostUndisclosed",UnconfirmedRouteBody(body,actor,arg.I("maxTurns")),true);
            }else{
                Record("NotSent",IsPathStop(a) && !Dispatched(a));
                Record("PathOnly",body.StartsWith("ERROR [PlayerPathUnavailable] ",StringComparison.Ordinal) &&
                    body.Contains("PathResultStatus=Fail") && body.Contains("No order sent.") &&
                    body.Contains("Battle admission was not tested.") && !body.Contains("SUCCESS:"),true);
            }
        }else{
            var flags=a.List("EngineFailureFlags").Select(x=>x.Value()).ToArray();
            var rows=fight[0].List("Reinforcements").Where(x=>x.P("ArmyGuid").Value()==actor && x.I("EmpireIndex")==e &&
                x.B("OwnCandidate") && x.B("IsVisibleToViewer") && x.I("TileIndex")==old[0].I("TileIndex")).ToArray();
            Record("RejectedByGame",RefusedJoin(a,start,flags) && Dispatched(a));
            bool dual=rows.Length==1 && rows[0].I("OrderCheckFrame")==start && rows[0].I("PositionJoinCheckFrame")==start &&
                rows[0].P("CanJoinHere").ValueKind==JsonValueKind.False && rows[0].P("PositionJoinAllowed").ValueKind==JsonValueKind.False;
            CheckValue("ReinforcementPreview",t,e,r,start,"TwoRefusals","blocked",dual?"blocked":"",dual?"Observed":"NotEstablished");
            Record("Rejection",body.StartsWith("ERROR [Invalid] Order OrderJoinBattle returned Invalid.",StringComparison.Ordinal) &&
                body.Contains("Engine validation ["+string.Join(", ",flags)+"].") && !body.Contains("SUCCESS:"),true);
        }
    }
}
