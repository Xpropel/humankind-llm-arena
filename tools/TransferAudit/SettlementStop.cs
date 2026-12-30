using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    const string CursorDenied="SettlementCursorUnconfirmed";
    const string CursorReceipt="SettlementCursorUnconfirmed. No order sent. Refresh the relevant player panel before deciding.";
    const string FogNotice="ERROR [SettlementCursorUnconfirmed] The move-and-found order was not confirmed. No route or site details are available under fog. "+
        "Check the selected army's current orders before choosing a new action.";
    readonly HashSet<(int,int,string,string)> withheldSites=[];
    static bool SiteNoPost(J response)=>response.S("ActionType")=="goto_and_settle" && response.S("ActionId")!="" &&
        response.P("Succeeded").ValueKind==JsonValueKind.False && response.P("IsTimeout").ValueKind==JsonValueKind.False &&
        response.P("OrderType").ValueKind==JsonValueKind.String && response.S("OrderType")=="" &&
        response.S("OrderResponse")==CursorDenied && response.S("Message")==CursorReceipt &&
        new[]{"PostOrderResponse","PostOrderResponseValue","FailureCode","EngineFailureFlags","ValidationFrame",
            "ValidationStatus","ValidationReadings","PathResultStatus"}.All(k=>response.P(k).ValueKind==JsonValueKind.Null);
    bool StoppedSite(J a)=>SiteNoPost(a) && a.S("Outcome")=="Rejected" &&
        withheldSites.Contains((a.I("Turn"),a.I("EmpireIndex"),a.S("ReceiptId"),a.S("ActionId")));
    static bool SiteActor(J actor,J p,int seat,int width,int height){
        var person=ArmyMark(actor);
        var roster=actor.List("Units").Select(x=>x.P("UnitGuid").Value()).ToArray();
        return KnownPosition(person,width,height,seat) && person.Id==p.S("armyGuid") && actor.P("OwnCondition").B("OwnRosterVerified") &&
            person.Tile.ToString()==p.S("expectedOrigin") && roster.Length>0 && actor.I("UnitsTotalCount")==roster.Length &&
            UniquePositive(roster) && string.Join(',',roster.OrderBy(id=>ulong.Parse(id)))==p.S("observedRoster");
    }

    void ReviewWithheldSite(J tool,J a,J response,string body,string? delivery)
    {
        if(a.S("OrderResponse")!=CursorDenied)return;
        int t=a.I("Turn"),e=a.I("EmpireIndex"),r=a.I("Round");
        var p=a.P("Parameters");var arg=Parse(tool.S("ArgumentsJson"));var proof=tool.P("Delivery");
        int from=proof.I("InputFrame"),to=proof.I("ReturnedFrame");
        void Fact(string key,bool ok,string? status=null)=>CheckValue("SettlementStop",t,e,r,from,key,"verified",ok?"verified":"",status);
        bool evidence=SiteNoPost(a) && response.I("OutcomeKind")==0 && SiteNoPost(response) &&
            a.S("ReceiptId")!="" && response.S("ActionId")==a.S("ActionId") && tool.S("ToolCallId")==a.S("ToolCallId") &&
            tool.S("ReceiptId")==a.S("ReceiptId") && tool.S("ErrorCode")==CursorDenied &&
            tool.I("OrderRows")==1 && tool.I("VerifiedActions")==0 && tool.P("Succeeded").ValueKind==JsonValueKind.False &&
            !Dispatched(a) && orders.Count(q=>q.I("Turn")==t && q.I("EmpireIndex")==e && q.S("ActionId")==a.S("ActionId"))==1;
        Fact("NoDispatch",evidence);if(!evidence)return;
        var data=views.Where(q=>q.S("ActionId")==a.S("ActionId") && q.S("ActionType")==a.S("ActionType") &&
            q.I("Turn")==t && q.I("Seat")==e && q.S("ToolName")=="found_outpost").OrderBy(q=>q.I("Seq")).ToArray();
        if(data is not [var prior,var last] || prior.S("Stage")!="pre_action" || last.S("Stage")!="post_reject" ||
            prior.I("SandboxFrame")!=from || last.I("SandboxFrame")!=to || prior.I("Seq")>=last.I("Seq") ||
            from<0 || to<from){Fact("PlayerPair",false,"Unbound");return;}
        J View(J x)=>ReadView(x.S("RelativePath"),t,e,x.I("SandboxFrame"),x.S("Sha256"),false);
        var b=View(prior);var f=View(last);var m=b.P("Meta");
        int w=m.I("WorldWidth"),h=m.I("WorldHeight"),x=arg.I("x"),y=arg.I("y");
        string id=p.S("armyGuid");
        if(w<=0 || h<=0 || (long)w*h>int.MaxValue || x<0 || y<0 || x>=w || y>=h || w!=f.P("Meta").I("WorldWidth") ||
            h!=f.P("Meta").I("WorldHeight") || !PositiveId(id) || arg.P("armyId").Value()!=id ||
            arg.S("mode")!="move" || p.EnumerateObject().Count()!=8 || !UniqueKeys(p) || p.S("siteSight")!="ExploredFogged" ||
            arg.I("maxTurns")<=0 || p.S("maxTurns")!=arg.I("maxTurns").ToString() ||
            arg.P("convertIntoCity").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            p.S("convertIntoCity")!=(arg.B("convertIntoCity")?"true":"false") || p.S("fromFrame")!=from.ToString() ||
            p.S("tileIndex")!=(w*y+x).ToString() || p.S("tileIndex")==p.S("expectedOrigin")){
            Fact("Selected",false);return;
        }
        var maps=b.P("Map");
        var hex=maps.List("ExploredHexTiles").Where(s=>s.I("TileIndex")==w*y+x).ToArray();
        J[] Own(J view)=>view.P("Military").List("OwnArmies").Where(q=>q.P("ArmyGuid").Value()==id).ToArray();
        if(!maps.B("HexTilesIncluded") || hex is not [var site] || site.I("Column")!=x || site.I("Row")!=y ||
            site.S("VisibilityState")!="ExploredFogged" || Own(b) is not [var actor] || !SiteActor(actor,p,e,w,h)){
            Fact("ActorAndRememberedSite",false);return;
        }
        Fact("ActorAndRememberedSite",true);
        withheldSites.Add((t,e,a.S("ReceiptId"),a.S("ActionId")));
        bool same=Own(f) is [var later] && SiteActor(later,p,e,w,h) && ArmyMark(actor)==ArmyMark(later);
        Fact("SamePositionAndRoute",same,same?null:"LaterChangeOrMissing");
        string stamp=$" Input F{from}, army {id} at ({actor.I("Column")},{actor.I("Row")}), selected site ({x},{y}), maxTurns={arg.I("maxTurns")}. "+
            "No alternative order was issued. A separate move alone cannot establish an outpost.";
        string notice=ActionBody(body,b,f,e);
        Fact("ScopedFeedback",notice==FogNotice || notice==FogNotice+stamp,delivery);
        Fact("InputDetails",notice==FogNotice+stamp,delivery??(notice==FogNotice?"NotReported":null));
    }
}
