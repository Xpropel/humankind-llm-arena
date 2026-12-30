using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    readonly HashSet<(int,int,string,string)> deniedDeposits=[];
    static bool ChannelNoPost(J a,string currency,string status)
    {
        if(currency is not ("Money" or "Population") || status is not ("Camp" or "Evolving" or "BeingSettled"))return false;
        string reason=$"Direct {currency} buyout is not allowed by native settlement UI rules (ChannelDenied(flags=None, status={status}, captured=False)).";
        return a.S("ActionType")=="buyout_available_construction" && a.S("ActionId").Length>0 &&
            a.P("OrderType").ValueKind==JsonValueKind.String && a.S("OrderType")=="" &&
            a.S("OrderResponse")=="BridgeRejected" && a.P("Succeeded").ValueKind==JsonValueKind.False &&
            a.P("IsTimeout").ValueKind==JsonValueKind.False && a.S("Message")==reason &&
            new[]{"PostOrderResponse","PostOrderResponseValue","FailureCode","EngineFailureFlags","ValidationFrame",
                "ValidationStatus","ValidationReadings","PathResultStatus","ObservedBuyout"}.All(k=>a.P(k).ValueKind==JsonValueKind.Null);
    }

    bool StoppedDeposit(J a)=>a.S("Outcome")=="Rejected" && a.S("ActionType")=="buyout_available_construction" &&
        deniedDeposits.Contains((a.I("Turn"),a.I("EmpireIndex"),a.S("ReceiptId"),a.S("ActionId")));

    void ReviewDeclinedDeposit(J tool,J a,J response,string body,string? delivery)
    {
        if(a.S("OrderResponse")!="BridgeRejected" || !a.S("Message").Contains("ChannelDenied("))return;
        int t=a.I("Turn"),e=a.I("EmpireIndex"),r=a.I("Round");
        var p=a.P("Parameters");var arg=Parse(tool.S("ArgumentsJson"));var proof=tool.P("Delivery");
        int from=proof.I("InputFrame"),to=proof.I("ReturnedFrame");
        void Fact(string key,bool ok,string? state=null)=>CheckValue("DepositStop",t,e,r,from,key,"verified",ok?"verified":"",state);
        string currency=p.S("currency"),place=p.S("settlementGuid"),item=p.S("constructibleName");
        if(!MemoryName(item) || !PositiveId(place) || currency is not ("Money" or "Population") ||
            p.ValueKind!=JsonValueKind.Object || arg.ValueKind!=JsonValueKind.Object || !UniqueKeys(arg) || !UniqueKeys(p) ||
            p.EnumerateObject().Count()!=5 || arg.EnumerateObject().Count()!=6 || arg.S("op")!="buyout" ||
            arg.S("currency")!=currency || arg.S("item")!=item || arg.S("cityId")!=place ||
            !int.TryParse(p.S("tileIndex"),out var tile) || tile<0 || p.S("tileIndex")!=tile.ToString() ||
            response.I("OutcomeKind")!=0 || a.S("ReceiptId")=="" || response.S("ActionId")!=a.S("ActionId") ||
            tool.S("ToolCallId")!=a.S("ToolCallId") || tool.S("ReceiptId")!=a.S("ReceiptId") ||
            tool.S("ErrorCode")!="BridgeRejected" || tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=0 ||
            tool.P("Succeeded").ValueKind!=JsonValueKind.False || Dispatched(a) ||
            orders.Count(q=>q.I("Turn")==t && q.I("EmpireIndex")==e && q.S("ActionId")==a.S("ActionId"))!=1){
            Fact("Identity",false);return;
        }
        var rows=views.Where(q=>q.S("ActionId")==a.S("ActionId") && q.S("ActionType")==a.S("ActionType") &&
            q.I("Turn")==t && q.I("Seat")==e && q.S("ToolName")=="develop_deposit").OrderBy(q=>q.I("Seq")).ToArray();
        if(rows is not [var prior,var last] || prior.S("Stage")!="pre_action" || last.S("Stage")!="post_reject" ||
            prior.I("SandboxFrame")!=from || last.I("SandboxFrame")!=to || prior.I("Seq")>=last.I("Seq") ||
            from<0 || to!=from){Fact("SameFrame",false,"Unbound");return;}
        J View(J x)=>ReadView(x.S("RelativePath"),t,e,x.I("SandboxFrame"),x.S("Sha256"),false);
        var first=View(prior);var after=View(last);
        ResourceSite? Site(J v)=>CheckSite(v,e,place,tile,arg.I("x"),arg.I("y"),item,false);
        if(Site(first) is not {} old || Site(after) is not {} fresh ||
            first.At("Meta.LoadId").Value()!=after.At("Meta.LoadId").Value() ||
            first.At("Meta.GameId").Value()!=after.At("Meta.GameId").Value() ||
            old.Home.S("Status")!=fresh.Home.S("Status") ||
            !p.S("review").Same(DepositReview(old.Deposit,e,t,place,currency)) ||
            !p.S("review").Same(DepositReview(fresh.Deposit,e,t,place,currency))){Fact("BoundSite",false,"Unbound");return;}
        var status=old.Home.S("Status");
        if(!ChannelNoPost(a,currency,status) || !ChannelNoPost(response,currency,status)){
            Fact("NoDispatch",false,"Unconfirmed");return;
        }
        deniedDeposits.Add((t,e,a.S("ReceiptId"),a.S("ActionId")));
        Fact("NoDispatch",true);
        Fact("SameBalancesAndAccess",old.Money==fresh.Money && old.Influence==fresh.Influence && old.Total==fresh.Total && old.Own==fresh.Own);
        string expected="ERROR [BridgeRejected] "+a.S("Message");
        Fact("ReturnedDenial",body==expected && proof.I("Schema")==1 && proof.I("BodyChars")==expected.Length &&
            proof.S("BodySha256").Same(Digest(expected)),delivery);
        if(old.Home.List("AvailableConstructions").Where(x=>x.S("DefinitionName")==item).Take(2).ToArray() is [var menu] &&
            menu.At("BuyoutInputs.SettlementStatus").Value()==status && menu.At("BuyoutInputs.InfluenceOnly").ValueKind==JsonValueKind.True &&
            old.Deposit.B("CanBuyWith"+currency))Fact("SiteCheckDoesNotGrantChannel",false,"LegacyContradiction");
    }
}
